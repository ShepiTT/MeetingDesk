using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace MeetingDesk {
 internal static class Data {
    public static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=64*1024*1024,RecursionLimit=80};}
    public static readonly string Home=Environment.GetEnvironmentVariable("MEETINGDESK_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MeetingDesk");
    public static readonly string LiveFile=Path.Combine(Home,"live.json");
    public static readonly string Glossary=Environment.GetEnvironmentVariable("MEETINGDESK_GLOSSARY_PATH")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      @"CompanyMeetingMinutes\profiles\default\glossary.json");
    public static readonly UTF8Encoding Utf8=new UTF8Encoding(false);
    public static void Save(string path,string text){
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(tmp,text,Utf8);if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static string ReadShared(string path){
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var r=new StreamReader(f,Encoding.UTF8,true))return r.ReadToEnd();
    }
    public static string Text(List<Segment> parts){
        return string.Join("\r\n\r\n",parts.Select((s,i)=>"["+s.Tag(i+1)+"]  "+s.text));
    }
    static readonly Regex Stamp=new Regex(@"^\s*(?:【|\[)?(?<t>(?:\d{1,3}:)?\d{1,3}:\d{2}(?:\.\d+)?)(?:\s*[-–—~至]\s*(?<e>(?:\d{1,3}:)?\d{1,3}:\d{2}(?:\.\d+)?))?(?:】|\])?\s*(?<words>.*)$");
    static double Seconds(string value){return value.Split(':').Aggregate(0.0,(v,x)=>v*60+double.Parse(x,System.Globalization.CultureInfo.InvariantCulture));}
    public static List<Segment> Parse(string text){
        var list=new List<Segment>();Segment current=null;
        text=Regex.Replace(text,@"(?ms)\A.{0,1800}?^逐字稿[ \t]*\r?\n","");
        text=Regex.Replace(text,@"(?m)^\s*WEBVTT[^\r\n]*|^\s*\d+\s*(?=\r?\n\d\d:\d\d:\d\d[.,]\d{3}\s*-->)","");
        text=Regex.Replace(text,@"(\d\d:\d\d:\d\d)[,.](\d{3})","$1.$2").Replace(" --> ","–");
        // ima may join an entire meeting into one paragraph with inline timestamps.
        text=Regex.Replace(text,@"(?<=[\p{IsCJKUnifiedIdeographs}，。！？、；,.!?’”])(?=(?:\d{1,2}:)?\d{2}:\d{2}(?![\d.:]))","\n");
        foreach(var raw in Regex.Split(text.Trim(),@"\r?\n")){
            string line=raw.Trim();if(line.Length==0)continue;var m=Stamp.Match(line);
            if(m.Success){
                current=new Segment{start=Seconds(m.Groups["t"].Value),end=m.Groups["e"].Success?(double?)Seconds(m.Groups["e"].Value):null,text=m.Groups["words"].Value.Trim()};list.Add(current);
            }else if(current!=null){current.text+=(current.text.Length==0?"":" ")+line;}
            else list.Add(new Segment{text=Regex.Replace(line,@"^\[段 \d+\]\s*","")});
        }
        return list.Where(s=>!string.IsNullOrWhiteSpace(s.text)).ToList();
    }
 }
 internal sealed class Alias{public string text{get;set;}public string mode{get;set;}}
 internal sealed class Entry{public string canonical{get;set;}public string source{get;set;}public string scope{get;set;}
    public string type{get;set;}public string name{get;set;}public string role{get;set;}public string unit{get;set;}public string quote{get;set;}
    public string valid_from{get;set;}public string valid_to{get;set;}public List<Alias> aliases{get;set;}}
 internal sealed class Terms{
    public List<Entry> entries{get;set;}
    public static Terms Load(){
        if(!File.Exists(Data.Glossary))return new Terms{entries=new List<Entry>()};
        var t=Data.Json().Deserialize<Terms>(Data.ReadShared(Data.Glossary));if(t==null||t.entries==null)throw new InvalidDataException("公司词库缺少 entries。");
        return t;
    }
    public string Display(){return entries.Count==0?"尚未载入公司词库。":string.Join("\r\n\r\n",entries.Select(e=>
      e.canonical+"\r\n"+string.Join("、",(e.aliases??new List<Alias>()).Select(a=>a.text+"（"+(a.mode=="auto"?"自动展开":"需核对")+"）"))+"\r\n来源："+e.source));}
 }
 internal sealed class Rules{
    sealed class MatchRule {public string Name;public bool Auto;}
    readonly Dictionary<string,List<MatchRule>> map=new Dictionary<string,List<MatchRule>>();
    readonly HashSet<string> names=new HashSet<string>();readonly Regex rx;
    public Rules(Terms terms){
        foreach(var e in terms.entries.Where(e=>!string.IsNullOrWhiteSpace(e.canonical)&&!string.IsNullOrWhiteSpace(e.source))){
            names.Add(e.canonical);foreach(var a in e.aliases??new List<Alias>()){
                if(string.IsNullOrWhiteSpace(a.text))continue;
                if(!map.ContainsKey(a.text))map[a.text]=new List<MatchRule>();
                map[a.text].Add(new MatchRule{Name=e.canonical,Auto=a.mode=="auto"&&string.IsNullOrWhiteSpace(e.scope)&&string.IsNullOrWhiteSpace(e.valid_from)&&string.IsNullOrWhiteSpace(e.valid_to)});
            }
        }
        var keys=names.Concat(map.Keys).Distinct().OrderByDescending(k=>k.Length).Select(Regex.Escape).ToArray();
        if(keys.Length>0)rx=new Regex(string.Join("|",keys));
    }
    public string Apply(string s,Action<string> review){
        if(rx==null)return s;return rx.Replace(s,m=>{
            List<MatchRule> hits;if(!map.TryGetValue(m.Value,out hits))return m.Value;
            var choices=hits.Select(h=>h.Name).Distinct().ToList();if(names.Contains(m.Value)&&!choices.Contains(m.Value))choices.Add(m.Value);
            if(choices.Count==1&&(choices[0]==m.Value||hits.All(h=>h.Auto)))return choices[0];
            review("「"+m.Value+"」可能指"+string.Join("、",choices)+"。");return m.Value;
        });
    }
 }
 internal static class Minutes {
    internal const string Prompt="请按直属领导阅读习惯，以中文写会议纪要。按议题写进展、已定事项、待办与待确认项，引用原段号或时间。人名及产品按有来源且可自动替换的词库规范，含糊的品牌、数量、否定词和截止时间保留待核；请勿从任职推断分工。";
    static readonly string[] Names={"会议进展","会议决定","行动事项","待确认"};
    static readonly Regex Doubt=new Regex("是否|是不是|能不能|待确认|待核|有待|不确定|还不清楚|待回听|[？?]|尚未确定|没有决定|未决定|可能|问问|还没确定|需要核实|建议|提议|待.{0,6}决定|(?:让|等|由).{0,12}决定|[0-9%％].{0,5}还是.{0,5}[0-9]|暂定|还要谈");
    static readonly Regex Decision=new Regex("会议决定|本次决定|经讨论决定|已决定|决定(?:由|将|按|自|采用|取消|停止|执行|暂停|保留|调整|开始|启用|恢复)|确定采用|同意采用|达成一致|最终定为|一致同意|会议通过");
    static readonly Regex Action=new Regex("请.{0,20}(?:确认|核对|提交|跟进|整理|协调|完成|负责)|负责|跟进|安排|接下来|将于|需要|计划|务必|之前|截至|要求|落实|交付|预计|提交|会(?:再|先)?确认|(?:先|再)(?:核对|更新|确认)|准备");
    static readonly Regex Progress=new Regex("已[经完]|完成|进展|目前|正在|到货|修复|产量|库存|销量|改造|上线|反馈|验收|生产");
    sealed class Point{public int Section,Index,Rank;public string Tag,Text;}
    public static string Build(List<Segment> parts,Terms terms){
        if(parts.Count==0)throw new ArgumentException("请先导入或转写会议内容。");
        var rules=new Rules(terms);var points=new List<Point>();var seen=new HashSet<string>();var notes=new List<string>();
        for(int i=0;i<parts.Count;i++){
            var seg=parts[i];string tag=seg.Tag(i+1);
            string content=Regex.Replace(seg.text,@"(?<=[，,])(?=(?:剩余|剩下|下一批|后续|接下来)(?:.{0,30})(?:安排|准备|计划|将于|需要))","\n");
            foreach(var piece in Regex.Matches(content,@"[^。！？!?\r\n；;]+[。！？!?；;]?").Cast<Match>()){
                string raw=piece.Value.Trim();if(raw.Length<5||!seen.Add(raw))continue;
                var hints=new List<string>();string s=rules.Apply(raw,hints.Add);
                foreach(string hint in hints.Distinct())notes.Add("["+tag+"] "+hint+" 原话："+raw);
                s=Regex.Replace(s,@"^(?:现在开始(?:本周|今天|本次)?的?(?:工作)?(?:例会|会议)[，,。 ]*|嗯[，, ]*|呃[，, ]*|然后[，, ]+|最后[，, ]+|我们(?=先))+", "").Trim().TrimEnd('，',',','；',';');
                if(s.Length<5||Regex.IsMatch(s,@"^(?:好[的了]?|谢谢(?:大家|各位)?|辛苦(?:大家|各位)?了?|今天(?:的)?会(?:议)?就到这里|散会|大家好|稍等(?:一下)?)[。！!，, ]*$"))continue;
                if(!Regex.IsMatch(s,@"[。！？!?]$"))s+="。";
                int section=Doubt.IsMatch(s)?3:Decision.IsMatch(s)?1:Action.IsMatch(s)?2:0;
                int rank=(Progress.IsMatch(s)?4:0)+(Action.IsMatch(s)?3:0)+(Regex.IsMatch(s,@"\d|本周|周[一二三四五六日]|车间|部门")?2:0)
                  +(s.Length>=12&&s.Length<=110?2:0)-(s.Length>160?3:0)-Regex.Matches(s,@"那个|呃|就是说|然后然后|我们我们").Count;
                points.Add(new Point{Section=section,Index=points.Count,Rank=rank,Tag=tag,Text=s});
            }
        }
        var b=new StringBuilder("# 会议纪要\r\n");int emitted=0;
        for(int k=0;k<Names.Length;k++){
            var selected=points.Where(x=>x.Section==k).OrderByDescending(x=>x.Rank).ThenBy(x=>x.Index).Take(k==2?8:5).OrderBy(x=>x.Index).ToList();
            if(selected.Count==0)continue;b.Append("\r\n## ").AppendLine(Names[k]);
            foreach(var q in selected){b.Append("- ").Append(q.Text).Append("  [").Append(q.Tag).AppendLine("]");emitted++;}
        }
        if(emitted==0)b.AppendLine("\r\n原稿中可提炼的完整语句较少，请核对逐字稿。");
        if(notes.Count>0){b.AppendLine("\r\n## 称谓待核");foreach(var n in notes.Distinct().Take(12))b.Append("- ").AppendLine(n);}
        return b.ToString().TrimEnd();
    }
 }
}
