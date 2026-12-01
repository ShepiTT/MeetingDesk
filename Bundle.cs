using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace MeetingDesk {
 internal static class Bundle {
    const int Lzms=5;
    [DllImport("cabinet.dll",SetLastError=true)]static extern bool CreateCompressor(int algorithm,IntPtr allocator,out IntPtr handle);
    [DllImport("cabinet.dll",SetLastError=true)]static extern bool CreateDecompressor(int algorithm,IntPtr allocator,out IntPtr handle);
    [DllImport("cabinet.dll",SetLastError=true)]static extern bool Compress(IntPtr handle,byte[] src,UIntPtr srcBytes,byte[] dst,UIntPtr dstBytes,out UIntPtr written);
    [DllImport("cabinet.dll",SetLastError=true)]static extern bool Decompress(IntPtr handle,byte[] src,UIntPtr srcBytes,[Out]byte[] dst,UIntPtr dstBytes,out UIntPtr written);
    [DllImport("cabinet.dll")]static extern bool CloseCompressor(IntPtr handle);
    [DllImport("cabinet.dll")]static extern bool CloseDecompressor(IntPtr handle);

    static readonly string[] Files={"audiocpp_cli.exe","NAudio.dll","msvcp140.dll","msvcp140_codecvt_ids.dll","vcomp140.dll","vcruntime140.dll","vcruntime140_1.dll","example.m4a","LICENSE","NAudio-LICENSE.txt"};
    internal static readonly string Runtime=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"MeetingDesk\runtime\1.1.0");
    static Win32Exception NativeError(){return new Win32Exception(Marshal.GetLastWin32Error());}
#if BUNDLE_BUILD
    [DllImport("cabinet.dll",SetLastError=true)]static extern bool SetCompressorInformation(IntPtr handle,int option,ref uint value,UIntPtr bytes);
    internal static int Main(string[] args){
        IntPtr handle;if(!CreateCompressor(Lzms,IntPtr.Zero,out handle))throw NativeError();
        try{using(var stream=File.Create(args[1]))using(var output=new BinaryWriter(stream)){
            uint block=32u*1024*1024;if(!SetCompressorInformation(handle,1,ref block,(UIntPtr)4u))throw NativeError();
            foreach(var name in Files){
                byte[] raw=File.ReadAllBytes(Path.Combine(args[0],name));UIntPtr size=(UIntPtr)(uint)raw.Length,written;
                if(Compress(handle,raw,size,null,UIntPtr.Zero,out written)||Marshal.GetLastWin32Error()!=122)throw NativeError();
                byte[] packed=new byte[checked((int)written.ToUInt64())];
                if(!Compress(handle,raw,size,packed,(UIntPtr)(uint)packed.Length,out written))throw NativeError();
                output.Write(name);output.Write(raw.Length);output.Write(checked((int)written.ToUInt64()));
                using(var sha=SHA256.Create())output.Write(sha.ComputeHash(raw));output.Write(packed,0,checked((int)written.ToUInt64()));
            }
        }}finally{CloseCompressor(handle);}return 0;
    }
#endif
    static bool Matches(string path,int size,byte[] hash){
        if(!File.Exists(path)||new FileInfo(path).Length!=size)return false;
        using(var file=File.OpenRead(path))using(var sha=SHA256.Create())return sha.ComputeHash(file).SequenceEqual(hash);
    }
    internal static void Initialize(){
        using(var mutex=new Mutex(false,@"Local\MeetingDesk.Payload.1.1.0")){
            try{if(!mutex.WaitOne(TimeSpan.FromMinutes(2)))throw new IOException("程序组件正由另一个进程准备，请重试。");}catch(AbandonedMutexException){}
            try{Extract();}finally{mutex.ReleaseMutex();}
        }
        AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>new AssemblyName(e.Name).Name=="NAudio"?Assembly.LoadFrom(Path.Combine(Runtime,"NAudio.dll")):null;
    }
    static void Extract(){
        Directory.CreateDirectory(Runtime);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("runtime.bundle"))
        using(var reader=new BinaryReader(stream,Encoding.UTF8)){
            foreach(var name in Files){
                if(reader.ReadString()!=name)throw new InvalidDataException("内置组件清单不匹配。");
                int size=reader.ReadInt32(),packed=reader.ReadInt32();byte[] hash=reader.ReadBytes(32);
                string path=Path.Combine(Runtime,name);
                if(Matches(path,size,hash)){stream.Seek(packed,SeekOrigin.Current);continue;}
                byte[] source=reader.ReadBytes(packed),output=new byte[size];IntPtr handle;UIntPtr written;
                if(!CreateDecompressor(Lzms,IntPtr.Zero,out handle))throw NativeError();
                try{if(!Decompress(handle,source,(UIntPtr)(uint)source.Length,output,(UIntPtr)(uint)output.Length,out written))throw NativeError();}
                finally{CloseDecompressor(handle);}
                using(var sha=SHA256.Create())if(written.ToUInt64()!=(ulong)size||!sha.ComputeHash(output).SequenceEqual(hash))throw new InvalidDataException("内置组件校验失败。");
                string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{File.WriteAllBytes(tmp,output);if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}
                finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
        }
    }
 }
}
