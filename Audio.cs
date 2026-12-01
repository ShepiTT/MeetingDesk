using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace MeetingDesk {
 internal sealed class Segment {
    public string text { get; set; }
    public double? start { get; set; }
    public double? end { get; set; }
    public string Tag(int n) { return start.HasValue ? Clock(start.Value) : "段 " + n; }
    public static string Clock(double s) { return TimeSpan.FromSeconds(Math.Max(0,s)).ToString(s>=3600?@"hh\:mm\:ss":@"mm\:ss"); }
 }
 internal static class Audio {
#if PORTABLE
    public static readonly string Root=Bundle.Runtime;
#else
    public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
#endif
    static readonly WaveFormat Format=new WaveFormat(16000,16,1);
    static Process Engine(AsrModel model,string args) {
        string path=ModelStore.Find(model);
        if(path==null)throw new FileNotFoundException("请打开听记，在「语音模型」中下载 "+model.Name+"。",ModelStore.Target(model));
        var p=new Process {StartInfo=new ProcessStartInfo(Path.Combine(Root,"audiocpp_cli.exe"),
          "--task asr --family "+model.Id+" --backend "+model.Backend+" --language "+model.Language+" --model \""+path+"\" "+args) {
          WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
          RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8 }};
        return p;
    }
    static void Kill(Process p) {try{if(!p.HasExited)p.Kill();}catch(InvalidOperationException){} }
    static void Error(Process p,string err) {
        if(p.ExitCode!=0) throw new IOException("语音引擎运行失败。请检查所选模型及以下引擎信息。\n"+(err.Length>650?err.Substring(err.Length-650):err));
    }
    static bool Quiet(byte[] data,int n) {
        long sum=0;for(int i=0;i+1<n;i+=2)sum+=Math.Abs((int)(short)(data[i]|data[i+1]<<8));
        return sum<170L*(n/2);
    }
    public static string[] Devices() {return Enumerable.Range(0,WaveIn.DeviceCount).Select(i=>WaveIn.GetCapabilities(i).ProductName).ToArray();}
    public static bool HasSpeaker(){try{using(var en=new MMDeviceEnumerator())using(var d=en.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia))return d.State==DeviceState.Active;}catch(COMException){return false;}}
    // A run normally ends at a pause. The hard limit bounds model context during long meetings.
    static bool Cut(int bytes,int silence) {return (bytes>=32000*18 && silence>=360) || bytes>=32000*32;}
    public static List<Segment> FileText(AsrModel model,string path,Action<Segment,double,int> progress,CancellationToken ct) {
        if(!File.Exists(path))throw new FileNotFoundException("找不到录音文件。",path);
        var result=new List<Segment>();
        using(var src=new MediaFoundationReader(path))
        using(var pcm=new MediaFoundationResampler(src,Format))
        using(var block=new MemoryStream()){
          var frame=new byte[640];long offset=0;int silence=0,n;
          double duration=src.TotalTime.TotalSeconds;
          do{
            ct.ThrowIfCancellationRequested();n=pcm.Read(frame,0,frame.Length);
            if(n>0){block.Write(frame,0,n);silence=Quiet(frame,n)?silence+20:0;}
            if(block.Length>0 && (n==0||Cut((int)block.Length,silence))){
                double until=(offset+block.Length)/32000.0;
                string tmp=Path.Combine(Path.GetTempPath(),"meetingdesk-"+Guid.NewGuid().ToString("N")+".wav");
                string words;
                try{
                    using(var w=new WaveFileWriter(tmp,Format)){block.Position=0;block.CopyTo(w);}
                    words=Single(model,tmp,ct);
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
                var seg=new Segment{start=offset/32000.0,end=until,text=words};if(words.Length>0)result.Add(seg);
                offset+=block.Length;block.SetLength(0);block.Position=0;silence=0;
                if(progress!=null)progress(seg,until,duration>0?(int)Math.Min(100,until*100/duration):0);
            }
          }while(n>0);
        }
        return result;
    }
    static string Single(AsrModel model,string wav,CancellationToken ct){
        using(var p=Engine(model,model.OfflineOptions+" --mode offline --audio \""+wav+"\"")){
            p.Start();using(ct.Register(()=>Kill(p))){
              p.StandardInput.Close();var err=p.StandardError.ReadToEndAsync();var output=p.StandardOutput.ReadToEnd();p.WaitForExit();
              ct.ThrowIfCancellationRequested();Error(p,err.Result);
              var text=output.Split('\n').FirstOrDefault(s=>s.StartsWith("text_output=",StringComparison.Ordinal));
              if(text==null)throw new IOException("引擎未返回转写字段。");return text.Substring(12).Trim();
            }
        }
    }
    sealed class StreamPart : IDisposable {
        readonly Process p;
        readonly Task<string> err;
        readonly Task reader;
        readonly ManualResetEventSlim ready=new ManualResetEventSlim(false);
        public string Final {get; private set;}
        public StreamPart(AsrModel model,Action<string> partial,CancellationToken abort) {
            p=Engine(model,"--mode streaming --audio - --input-format s16le --input-rate 16000 "+model.StreamingOptions);
            p.Start();err=p.StandardError.ReadToEndAsync();
            reader=Task.Run(()=>{string line;while((line=p.StandardOutput.ReadLine())!=null){
                if(line.StartsWith("audio_input=stdin"))ready.Set();
                else if(line.StartsWith("partial_text="))partial(line.Substring(13));
                else if(line.StartsWith("text_output="))Final=line.Substring(12).Trim();
            }});
            try{
                var clock=Stopwatch.StartNew();
                while(!ready.Wait(50)){abort.ThrowIfCancellationRequested();if(p.HasExited){Error(p,err.Result);throw new IOException("引擎未就绪。");}
                    if(clock.Elapsed.TotalSeconds>100)throw new TimeoutException("加载模型超时。");}
            }catch{Dispose();throw;}
        }
        public void Write(byte[] data){p.StandardInput.BaseStream.Write(data,0,data.Length);}
        public string Finish(CancellationToken abort){
            p.StandardInput.Close();
            while(!p.WaitForExit(100))abort.ThrowIfCancellationRequested();reader.GetAwaiter().GetResult();Error(p,err.Result);
            if(Final==null)throw new IOException("没有收到本段最终字幕。");return Final;
        }
        public void Dispose(){Kill(p);try{reader.Wait(2000);}catch(AggregateException){}p.Dispose();ready.Dispose();}
    }
    // Stop ends capture and drains the queue. Abort is reserved for closing the window or errors.
    public static void Live(AsrModel model,string replay,int device,Action<double,string> partial,Action<Segment> completed,Action ready,CancellationToken stop,CancellationToken abort){
        using(var queue=new BlockingCollection<byte[]>(3000))
        using(var quit=CancellationTokenSource.CreateLinkedTokenSource(stop,abort)){
          long cursor=0;int count=0,silence=0;StreamPart part=null;Task input=null;var draft=new StringBuilder();
          Func<StreamPart> open=()=>new StreamPart(model,t=>{draft.Append(t);partial(cursor/32000.0,draft.ToString());},quit.Token);
          try{
            part=open();input=Task.Run(()=>{try{if(replay!=null)Replay(replay,queue,quit.Token);else if(device==-1)Loopback(queue,quit.Token);else Capture(device,queue,quit.Token);}
                    finally{queue.CompleteAdding();}});ready();
            foreach(var buf in queue.GetConsumingEnumerable(abort)){
                if(part==null){draft.Clear();part=new StreamPart(model,t=>{draft.Append(t);partial(cursor/32000.0,draft.ToString());},abort);}
                part.Write(buf);count+=buf.Length;silence=Quiet(buf,buf.Length)?silence+(buf.Length/32):0;
                if(Cut(count,silence)){
                    string final=part.Finish(abort);
                    completed(new Segment{start=cursor/32000.0,end=(cursor+count)/32000.0,text=final});
                    part.Dispose();part=null;cursor+=count;count=0;silence=0;
                }
            }
            if(part!=null && count>0)completed(new Segment{start=cursor/32000.0,end=(cursor+count)/32000.0,text=part.Finish(abort)});
            input.GetAwaiter().GetResult();
          }finally{quit.Cancel();if(part!=null)part.Dispose();if(input!=null)try{input.GetAwaiter().GetResult();}catch(OperationCanceledException){}}
        }
    }
    static void Replay(string path,BlockingCollection<byte[]> q,CancellationToken ct){
        using(var src=new MediaFoundationReader(path))
        using(var pcm=new MediaFoundationResampler(src,Format)){
          var clock=Stopwatch.StartNew();long sent=0;int n;var frame=new byte[640];
          while(!ct.IsCancellationRequested && (n=pcm.Read(frame,0,frame.Length))>0){
              sent+=n;int wait=(int)(sent/32-clock.ElapsedMilliseconds);if(wait>0&&ct.WaitHandle.WaitOne(wait))break;
              var copy=new byte[n];Buffer.BlockCopy(frame,0,copy,0,n);q.Add(copy,ct);
          }
        }
    }
    static void Capture(int index,BlockingCollection<byte[]> q,CancellationToken ct){
        using(var mic=new WaveInEvent{DeviceNumber=index,WaveFormat=Format,BufferMilliseconds=40})
        using(var ended=new ManualResetEventSlim(false)){
          Exception problem=null;
          mic.DataAvailable+=(s,e)=>{if(ct.IsCancellationRequested||e.BytesRecorded==0)return;var copy=new byte[e.BytesRecorded];
              Buffer.BlockCopy(e.Buffer,0,copy,0,copy.Length);if(!q.TryAdd(copy)){problem=new IOException("识别处理跟不上音频输入，缓冲区已满。");ended.Set();}};
          mic.RecordingStopped+=(s,e)=>{if(e.Exception!=null)problem=e.Exception;ended.Set();};
          mic.StartRecording();WaitHandle.WaitAny(new[]{ct.WaitHandle,ended.WaitHandle});mic.StopRecording();ended.Wait(2000);
          if(problem!=null)throw problem;
        }
    }
    static void Loopback(BlockingCollection<byte[]> q,CancellationToken ct){
        using(var capture=new WasapiLoopbackCapture())
        using(var ended=new ManualResetEventSlim(false)){
          var fmt=capture.WaveFormat;var ext=fmt as WaveFormatExtensible;
          bool floating=fmt.Encoding==WaveFormatEncoding.IeeeFloat||(ext!=null&&ext.SubFormat==new Guid("00000003-0000-0010-8000-00aa00389b71"));
          int width=fmt.BitsPerSample/8,phase=0,frames=0;double sum=0;Exception problem=null;
          if(fmt.SampleRate<16000||width<2||width>4||(floating&&width!=4))throw new IOException("当前播放设备的混音格式不受支持。请选用 44.1 或 48 kHz。");
          capture.DataAvailable+=(s,e)=>{try{if(ct.IsCancellationRequested)return;using(var pcm=new MemoryStream()){
            for(int pos=0;pos+fmt.BlockAlign<=e.BytesRecorded;pos+=fmt.BlockAlign){
                double sample=0;for(int c=0;c<fmt.Channels;c++){int k=pos+c*width;var b=e.Buffer;
                    if(floating)sample+=BitConverter.ToSingle(b,k);
                    else if(width==2)sample+=BitConverter.ToInt16(b,k)/32768.0;
                    else if(width==4)sample+=BitConverter.ToInt32(b,k)/2147483648.0;
                    else sample+=((b[k]<<8|b[k+1]<<16|b[k+2]<<24)>>8)/8388608.0;}
                sum+=sample/fmt.Channels;frames++;phase+=16000;
                if(phase>=fmt.SampleRate){short v=(short)Math.Max(-32768,Math.Min(32767,sum/frames*32768));pcm.WriteByte((byte)v);pcm.WriteByte((byte)(v>>8));phase-=fmt.SampleRate;sum=0;frames=0;}
            }
            if(pcm.Length>0&&!q.TryAdd(pcm.ToArray()))throw new IOException("电脑声音缓冲区已满。");
          }}catch(Exception ex){problem=ex;ended.Set();}};
          capture.RecordingStopped+=(s,e)=>{if(e.Exception!=null)problem=e.Exception;ended.Set();};
          capture.StartRecording();WaitHandle.WaitAny(new[]{ct.WaitHandle,ended.WaitHandle});capture.StopRecording();ended.Wait(2000);
          if(problem!=null)throw problem;
        }
    }
 }
}
