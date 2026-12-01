using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MeetingDesk {
 internal static class Mcp {
    static readonly object Gate=new object();
    sealed class Job {public string State="running",Error="";public int Pct;public AsrModel Model;public List<Segment> Parts=new List<Segment>();public CancellationTokenSource Stop=new CancellationTokenSource();public Task Worker;}
    static readonly Dictionary<string,Job> Jobs=new Dictionary<string,Job>();static bool initialized;
    static object O(params object[] pairs){var d=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)d.Add((string)pairs[i],pairs[i+1]);return d;}
    static Dictionary<string,object> Dict(object a){return a as Dictionary<string,object>??new Dictionary<string,object>();}
    static object Val(Dictionary<string,object>d,string key){object v;return d.TryGetValue(key,out v)?v:null;}
    static string Str(Dictionary<string,object>d,string key){return Val(d,key) as string??"";}
    static object S(string desc){return O("type","string","description",desc);}
    static object Tool(string name,string desc,object props,params string[] required){return O("name",name,"description",desc,"inputSchema",O("type","object","properties",props,"required",required,"additionalProperties",false));}
    static object[] Tools(){return new[]{
      Tool("meeting_status","查看模型、运行后端和本机词库状态。",O()),
      Tool("list_models","列出支持的本地模型、安装状态和已选择的模型。",O()),
      Tool("transcribe_audio","启动本地录音转写，返回 job_id。在同一连接中用 get_transcription 轮询。",O("path",S("本机录音的绝对路径，可用 m4a、wav 或 mp3。"),"model_id",O("type","string","enum",ModelStore.All.Select(m=>m.Id).ToArray(),"description","本次使用的模型，省略时使用桌面选择。")),"path"),
      Tool("get_transcription","按页读取带时间的转写及进度，用 next_offset 翻页。",O("job_id",S("转写任务编号"),"offset",O("type","integer","minimum",0)),"job_id"),
      Tool("cancel_transcription","停止当前连接中的指定转写任务。",O("job_id",S("转写任务编号")),"job_id"),
      Tool("get_live_captions","读取桌面程序当前或最近一次的实时字幕，含状态与时间。",O("offset",O("type","integer","minimum",0))),
      Tool("get_glossary","读取公司词库中已确认的称谓、简称、来源和复核方式。",O()),
      Tool("summarize_meeting","从逐字稿或已完成的转写任务提炼中文纪要草稿，按公司称谓校订并保留来源。",O("text",S("中文逐字稿，可带时间；和 job_id 二选一"),"job_id",S("本连接已完成的转写任务编号")))
    };}
    static int Offset(Dictionary<string,object> args){var n=Val(args,"offset");if(n==null)return 0;if(!(n is int)||(int)n<0)throw new ArgumentException("offset 应为非负整数。");return (int)n;}
    static Job Find(string id){Job j;if(!Jobs.TryGetValue(id,out j))throw new ArgumentException("本连接找不到该任务。");return j;}
    static object Call(string name,Dictionary<string,object> args){
        if(name=="meeting_status"){
            var active=ModelStore.Active();var path=ModelStore.Find(active);
            return O("model",path??ModelStore.Target(active),"model_id",active.Id,"model_present",path!=null,"backend",active.Backend,"glossary_count",Terms.Load().entries.Count);
        }
        if(name=="list_models"){var active=ModelStore.Active();return O("active_model_id",active.Id,"models",ModelStore.All.Select(m=>
            O("model_id",m.Id,"name",m.Name,"backend",m.Backend,"installed",ModelStore.Find(m)!=null,"download_bytes",m.Size)).ToArray());}
        if(name=="get_glossary")return Terms.Load();
        if(name=="get_live_captions"){
            if(!File.Exists(Data.LiveFile))return O("state","idle","segments",new object[0],"partial","");
            var snap=Dict(Data.Json().DeserializeObject(Data.ReadShared(Data.LiveFile)));string state=Str(snap,"state");
            if(state=="listening"||state=="loading"||state=="stopping"){
              try{using(var owner=Process.GetProcessById(Convert.ToInt32(Val(snap,"pid")))){if(owner.ProcessName!="MeetingDesk")snap["state"]="interrupted";}}
              catch(ArgumentException){snap["state"]="interrupted";}
            }
            var all=Val(snap,"segments") as object[]??new object[0];int offset=Offset(args);
            var page=all.Skip(offset).Take(50).ToArray();snap["segments"]=page;snap["total"]=all.Length;snap["next_offset"]=(offset+page.Length<all.Length)?(object)(offset+page.Length):null;return snap;
        }
        if(name=="transcribe_audio"){
            string f=Str(args,"path");if(!Path.IsPathRooted(f)||!File.Exists(f))throw new ArgumentException("请提供存在的本机录音绝对路径。");
            var model=args.ContainsKey("model_id")?ModelStore.ById(Str(args,"model_id")):ModelStore.Active();
            if(model==null)throw new ArgumentException("未知语音模型，请用 list_models 查看 model_id。");
            if(ModelStore.Find(model)==null)throw new FileNotFoundException("请先在听记的「语音模型」中下载 "+model.Name+"。");
            string id=Guid.NewGuid().ToString("N");var job=new Job{Model=model};
            lock(Gate){if(Jobs.Values.Count(j=>j.State=="running")>=1)throw new InvalidOperationException("另一个录音正在转写，请待其结束。");
                if(Jobs.Count>=32){var old=Jobs.First(kv=>kv.Value.State!="running");old.Value.Stop.Dispose();Jobs.Remove(old.Key);}
                Jobs.Add(id,job);}
            job.Worker=Task.Run(()=>{try{Audio.FileText(model,f,(part,t,pct)=>{lock(Gate){job.Pct=pct;if(part.text.Length>0)job.Parts.Add(part);}},job.Stop.Token);
                 lock(Gate){job.Pct=100;job.State="done";}}
              catch(OperationCanceledException){lock(Gate)job.State="cancelled";}
              catch(Exception e){lock(Gate){job.State="error";job.Error=e.Message;}}});
            return O("job_id",id,"model_id",model.Id,"state","running");
        }
        if(name=="get_transcription"){lock(Gate){var job=Find(Str(args,"job_id"));int offset=Offset(args);var page=job.Parts.Skip(offset).Take(50).ToArray();
               return O("state",job.State,"model_id",job.Model.Id,"percent",job.Pct,"error",job.Error,"segments",page,"next_offset",offset+page.Length,"total",job.Parts.Count);}}
        if(name=="cancel_transcription"){lock(Gate){var job=Find(Str(args,"job_id"));job.Stop.Cancel();return O("state",job.State=="running"?"cancelling":job.State);}}
        if(name=="summarize_meeting"){string input=Str(args,"text"),id=Str(args,"job_id");List<Segment> parts;
            if((input.Length==0)==(id.Length==0))throw new ArgumentException("请提供 text 或 job_id 中的一项。");
            if(input.Length>0)parts=Data.Parse(input);else lock(Gate){var job=Find(id);if(job.State!="done")throw new InvalidOperationException("任务尚未成功结束。");parts=job.Parts.ToList();}
            return Minutes.Build(parts,Terms.Load());
        }
        throw new ArgumentException("未知工具："+name);
    }
    sealed class RpcException:Exception {public int Code;public RpcException(int code,string msg):base(msg){Code=code;}}
    static object Respond(string method,Dictionary<string,object> p){
        if(method=="initialize"){string requested=Str(p,"protocolVersion");
            string[] supported={"2025-11-25","2025-06-18","2025-03-26","2024-11-05"};
            initialized=true;return O("protocolVersion",supported.Contains(requested)?requested:supported[0],"capabilities",O("tools",O(),"prompts",O()),"serverInfo",O("name","meeting-desk","version","1.3.0"));}
        if(method=="ping")return O();
        if(!initialized)throw new RpcException(-32002,"请先初始化。");
        if(method=="tools/list")return O("tools",Tools());
        if(method=="prompts/list")return O("prompts",new[]{O("name","draft_minutes","description","让当前 AI 按公司词库撰写给直属领导的会议纪要。","arguments",new[]{O("name","transcript","description","带来源的会议逐字稿","required",true)})});
        if(method=="prompts/get"){
            if(Str(p,"name")!="draft_minutes")throw new RpcException(-32602,"未知提示模板。");
            var input=Str(Dict(Val(p,"arguments")),"transcript");if(string.IsNullOrWhiteSpace(input))throw new RpcException(-32602,"缺少逐字稿。");
            return O("messages",new[]{O("role","user","content",O("type","text","text",Minutes.Prompt+"\n\n公司词库\n"+Terms.Load().Display()+"\n\n逐字稿\n"+input))});
        }
        if(method=="tools/call"){try{var result=Call(Str(p,"name"),Dict(Val(p,"arguments")));return O("content",new[]{O("type","text","text",result as string??Data.Json().Serialize(result))},"isError",false);}
            catch(Exception e){return O("content",new[]{O("type","text","text",e.Message)},"isError",true);}}
        throw new RpcException(-32601,"未知方法。");
    }
    public static void Serve(){
        using(var reader=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8))
        using(var writer=new StreamWriter(Console.OpenStandardOutput(),Data.Utf8){AutoFlush=true}){
          string line;while((line=reader.ReadLine())!=null){object id=null,reply;
            try{Dictionary<string,object> req;try{req=Dict(Data.Json().DeserializeObject(line));}catch(Exception){throw new RpcException(-32700,"JSON 解析失败。");}
              id=Val(req,"id");string method=Str(req,"method");if(Str(req,"jsonrpc")!="2.0"||method.Length==0)throw new RpcException(-32600,"无效请求。");
              if(!req.ContainsKey("id"))continue;
              reply=O("jsonrpc","2.0","id",id,"result",Respond(method,Dict(Val(req,"params"))));}
            catch(Exception e){var rpc=e as RpcException;reply=O("jsonrpc","2.0","id",id,"error",O("code",rpc!=null?rpc.Code:-32603,"message",e.Message));}
            writer.WriteLine(Data.Json().Serialize(reply));
          }
        }
        Job[] active;lock(Gate)active=Jobs.Values.Where(j=>j.State=="running").ToArray();foreach(var j in active)j.Stop.Cancel();
        Task.WaitAll(active.Where(j=>j.Worker!=null).Select(j=>j.Worker).ToArray());
    }
 }
}
