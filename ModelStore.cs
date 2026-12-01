using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace MeetingDesk {
 internal sealed class AsrModel {
    internal readonly string Id, Name, Folder, FileName, Sha256, Remote, Backend, Language, StreamingOptions, OfflineOptions, Description;
    internal readonly long Size;
    internal AsrModel(string id,string name,string folder,string fileName,long size,string hash,string remote,string backend,string language,string streaming,string offline,string description){
        Id=id;Name=name;Folder=folder;FileName=fileName;Size=size;Sha256=hash;Remote=remote+"/"+fileName;
        Backend=backend;Language=language;StreamingOptions=streaming;OfflineOptions=offline;Description=description;
    }
    public override string ToString(){return Name;}
 }
 internal static class ModelStore {
    internal static readonly AsrModel R2T2=new AsrModel("confucius4_r2t2","Confucius4-R2T2","Confucius4-R2T2","r2t2-q4_k_m.gguf",
        1186939968,"d740d6636f2ea2f3736800c3c88a6e22ecb6c0f26c567fe22b0572ae9c2c4ec8",
        "/Nairod785/Confucius4-R2T2-Q4_K_M-GGUF/resolve/b1ea19256fb77a8d8ab7b091dc75378e15952605","vulkan","Chinese",
        "--session-option confucius4_r2t2.chunk_size_ms=320","","网易有道 · GGUF 社区量化 · Vulkan 显卡运行\n录音转写和流式字幕，边说边更新。");
    internal static readonly AsrModel SenseVoice=new AsrModel("sense_asr","SenseVoice Small","SenseVoice-Small","sensevoice-small-q8-audiocpp-v1.gguf",
        254211200,"4dedf169f625437fb336f2959674f399819729a765e184128c0e25a6e16ff0ec",
        "/FunAudioLLM/SenseVoiceSmall-GGUF-audiocpp/resolve/5c3fcfe748a8714216bc135476d5863084fddb72","cpu","zh",
        "--request-option audio_chunk_duration_sec=3 --request-option audio_chunk_mode=none","--request-option audio_chunk_mode=none",
        "FunAudioLLM · GGUF Q8 · CPU 运行\n中文录音转写和分段字幕，每攒约 3 秒语音识别一次。");
    internal static readonly AsrModel[] All={R2T2,SenseVoice};
    internal static AsrModel ById(string id){return Array.Find(All,m=>m.Id==id);}
    static string Preference {get{return Path.Combine(Data.Home,"asr-model.txt");}}
    internal static AsrModel Active(){
        try{return ById(Data.ReadShared(Preference).Trim())??R2T2;}
        catch(FileNotFoundException){return R2T2;}catch(DirectoryNotFoundException){return R2T2;}
    }
    internal static void Select(AsrModel model){Data.Save(Preference,model.Id);}
    internal static string DirectoryFor(AsrModel model){
        string custom=Environment.GetEnvironmentVariable("MEETINGDESK_MODEL_DIR");
        if(!String.IsNullOrWhiteSpace(custom))return Path.GetFullPath(model==R2T2?custom:Path.Combine(custom,model.Folder));
        var root=Directory.Exists(@"D:\")?@"D:\model":Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"MeetingDesk\models");
        return Path.Combine(root,model.Folder);
    }
    internal static string Target(AsrModel model){return Path.Combine(DirectoryFor(model),model.FileName);}
    const long LegacySize=1707168832;
    const string LegacyHash="a63616e8099b5776435f489637ed6be24e0dcf19d1c2e810eafe77d15878d024";
    static readonly object Gate=new object();
    static readonly System.Collections.Generic.Dictionary<string,DateTime> Verified=new System.Collections.Generic.Dictionary<string,DateTime>();
    static string Digest(string p,CancellationToken ct){
        using(var file=File.OpenRead(p))using(var sha=SHA256.Create()){
            byte[] buffer=new byte[1024*1024];int n;
            while((n=file.Read(buffer,0,buffer.Length))>0){ct.ThrowIfCancellationRequested();sha.TransformBlock(buffer,0,n,null,0);}
            sha.TransformFinalBlock(buffer,0,0);return BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
        }
    }
    static bool Check(string path,long length,string hash){
        var info=new FileInfo(path);if(!info.Exists||info.Length!=length)return false;
        DateTime stamp;if(Verified.TryGetValue(path,out stamp)&&stamp==info.LastWriteTimeUtc)return true;
        if(Digest(path,CancellationToken.None)!=hash)return false;
        Verified[path]=info.LastWriteTimeUtc;return true;
    }
    internal static string Find(AsrModel model){
        lock(Gate){
            if(model==R2T2){
                string legacy=Path.Combine(DirectoryFor(model),"r2t2-q4_k_m-cuda.gguf");
                if(Check(legacy,LegacySize,LegacyHash))return legacy;
            }
            var target=Target(model);return Check(target,model.Size,model.Sha256)?target:null;
        }
    }
    static void Fetch(AsrModel model,string host,string part,Action<long,string> progress,CancellationToken ct){
        long offset=File.Exists(part)?new FileInfo(part).Length:0;
        long last=Math.Min(offset+16L*1024*1024,model.Size)-1;
        var uri="https://"+host+model.Remote+"?download=true&start="+offset+"&end="+last;
        var req=(HttpWebRequest)WebRequest.Create(uri);
        req.UserAgent="MeetingDesk/1.3";req.Timeout=35000;req.ReadWriteTimeout=35000;
        req.AddRange(offset,last);
        using(ct.Register(req.Abort)){
          try{
            using(var res=(HttpWebResponse)req.GetResponse()){
                long end=model.Size-1;
                if(res.StatusCode==HttpStatusCode.PartialContent){
                    string range=res.Headers["Content-Range"]??"";
                    var match=System.Text.RegularExpressions.Regex.Match(range,@"^bytes (\d+)-(\d+)/(\d+)$");
                    if(!match.Success||long.Parse(match.Groups[1].Value)!=offset||long.Parse(match.Groups[3].Value)!=model.Size)throw new IOException("下载服务器返回的续传位置不符。");
                    end=long.Parse(match.Groups[2].Value);if(end<offset||end>=model.Size)throw new IOException("无效下载范围。");
                }else if(res.StatusCode==HttpStatusCode.OK){offset=0;}
                else throw new IOException("模型下载响应异常。");
                if(res.ContentLength>=0&&res.ContentLength!=end-offset+1)throw new IOException("模型文件长度不符。");
                using(var output=new FileStream(part,offset==0?FileMode.Create:FileMode.Open,FileAccess.Write,FileShare.Read))
                using(var input=res.GetResponseStream()){
                    if(output.Length!=offset)throw new IOException("临时文件的续传位置已改变。");output.Position=offset;
                    var buffer=new byte[256*1024];long before=offset;int n;var tick=System.Diagnostics.Stopwatch.StartNew();
                    while((n=input.Read(buffer,0,buffer.Length))>0){
                        ct.ThrowIfCancellationRequested();if(offset+n>end+1)throw new IOException("模型文件超出预期长度。");
                        output.Write(buffer,0,n);offset+=n;if(tick.ElapsedMilliseconds>250){progress(offset,host);tick.Restart();}
                    }
                    if(offset<=before||offset!=end+1)throw new EndOfStreamException("下载中断，已保存进度。");
                    progress(offset,host);
                }
            }
          }catch(WebException){ct.ThrowIfCancellationRequested();throw;}
        }
    }
    internal static string Download(AsrModel model,Action<long,string> progress,CancellationToken ct){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        string ready=Find(model);if(ready!=null)return ready;
        Directory.CreateDirectory(DirectoryFor(model));string target=Target(model);string part=target+".part";
        FileStream guard;
        try{guard=new FileStream(target+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);}
        catch(IOException){throw new IOException("模型目录正在使用或无法写入，请稍后重试。");}
        using(guard){
            ready=Find(model);if(ready!=null)return ready;
            if(File.Exists(part)&&new FileInfo(part).Length>model.Size)File.Delete(part);
            string[] hosts={"huggingface.co","hf-mirror.com"};int failures=0;
            while(!File.Exists(part)||new FileInfo(part).Length<model.Size){
                ct.ThrowIfCancellationRequested();string host=hosts[failures%hosts.Length];
                progress(File.Exists(part)?new FileInfo(part).Length:0,host);
                try{Fetch(model,host,part,progress,ct);}
                catch(Exception e){ct.ThrowIfCancellationRequested();if(!(e is IOException)&&!(e is WebException))throw;
                    if(++failures>=4)throw new IOException("下载未完成，进度已保存。请检查网络后重试。\n"+e.Message,e);}
            }
            progress(model.Size,"正在校验 SHA-256");
            if(Digest(part,ct)!=model.Sha256){File.Delete(part);throw new InvalidDataException("模型校验失败，已清除损坏的下载，请重试。");}
            ct.ThrowIfCancellationRequested();if(File.Exists(target))File.Replace(part,target,null);else File.Move(part,target);
            lock(Gate){Verified[target]=File.GetLastWriteTimeUtc(target);}return target;
        }
    }
 }
}
