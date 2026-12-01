using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading;

namespace MeetingDesk {
 internal sealed class Candidate {
    public bool Pick {get;set;} public bool Auto {get;set;}
    public string Kind{get;set;} public string Canonical{get;set;} public string Aliases{get;set;}
    public string Source{get;set;} public string Quote{get;set;} public string Status{get;set;}
    public string FilePath,Location,Name,Role,Unit;
 }
 internal sealed class ScanReport {
    public readonly List<Candidate> Rows=new List<Candidate>();
    public readonly List<string> Details=new List<string>();
    public int Read,Ignored,Failed;
 }
 internal static class GlossaryImport {
    static readonly Dictionary<string,string> Headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    internal static readonly Dictionary<string,string> Types=new Dictionary<string,string>{{"人员","person"},{"部门","department"},{"品牌","brand"},{"产品","product"},{"型号","model"},{"术语","term"}};
    static GlossaryImport(){
        Add("name","姓名 人名 员工姓名 人员姓名 真实姓名 联系人 负责人");Add("role","职务 岗位 职位 职称");Add("unit","部门 部门名 部门名称 所属部门 所属车间 科室 单位名称");
        Add("brand","品牌 品牌名 品牌名称");Add("product","产品 产品名称 产品名 商品名称 商品名 品名 物料名称");
        Add("model","型号 产品型号 SKU 物料编码");Add("canonical","正式名称 标准名称 全称 正式写法 规范名称 标准词 词条");
        Add("alias","别名 别称 简称 简写 俗称 口头称呼 俗名 内部叫法 会上简称");
        Add("nameAlias","人员简称 人员别名 姓名简称");Add("unitAlias","部门简称");Add("brandAlias","品牌简称");Add("productAlias","产品简称 商品简称");Add("type","类型 类别 词条类型");
    }
    static void Add(string field,string words){foreach(var s in words.Split(' '))Headers[s]=field;}
    static string Norm(string s){return (s??"").Trim().Trim('*','#','"','“','”','‘','’','《','》').Trim();}
    static string Head(string s){string key;var label=Regex.Replace(Norm(s),@"[（(](?:必填|选填)[）)]$","").TrimEnd('：',':','*').Replace(" ","");return Headers.TryGetValue(label,out key)?key:"";}
    static Regex Labels(){return new Regex(@"(?<![A-Za-z])(?<k>"+string.Join("|",Headers.Keys.OrderByDescending(s=>s.Length).Select(Regex.Escape))+@")\s*(?:\*\*)?\s*[:：]\s*",RegexOptions.IgnoreCase);}
    static readonly Lazy<Regex> LabelPattern=new Lazy<Regex>(Labels);
    static readonly Regex AliasForm=new Regex(@"^(?<full>[^，,（(]{1,85})[，,（(]\s*(?:以下简称|内部简称|简称|别名|俗称|也称|会上称|会上叫)(?:为|是)?\s*[:：]?\s*(?<short>[^）)，,；;。]{1,50})(?:[）)]|$)");
    static readonly Regex ProseAlias=new Regex(@"(?:^|[，,；;。！!？?\n])\s*(?:(?:本公司|我司|本次|公司)?(?:的)?(?:品牌|产品|部门)(?:名(?:称)?)?(?:为|是|叫作|叫做)?\s*)?(?<n>[A-Za-z0-9\u3400-\u9fff·“”‘’《》_-]{2,40})\s*[（(，,]\s*(?:以下简称|内部简称|简称|俗称|会上称|会上叫|内部称)(?:是|为)?\s*[:：]?\s*[“‘「""]?(?<a>[A-Za-z0-9\u3400-\u9fff·_-]{1,22})[”’」""]?(?=[）)。，,、；;\s]|$)");
    const string Surnames="赵钱孙李周吴郑王冯陈褚卫蒋沈韩杨朱秦尤许何吕施张孔曹严华金魏陶姜戚谢邹喻柏水窦章云苏潘葛范彭郎鲁韦昌马苗凤花方俞任袁柳史唐费薛雷贺倪汤滕殷罗毕郝邬安常傅皮卞齐康伍余元顾孟平黄和穆萧尹姚邵汪祁毛禹狄米贝明臧计伏成戴谈宋茅庞熊纪舒项祝董梁杜阮蓝闵席季贾路娄危江童颜郭梅盛林钟徐邱骆高夏蔡田胡凌霍虞万支柯管卢莫经房解应宗丁宣邓单洪左石崔龚程刘曾叶廖赖白欧肖龙黎段邢谷";
    const string Roles="副总经理|总经理|副厂长|厂长|副主任|主任|副经理|经理|主管|组长|班长|部长|工程师|总监|专员";
    static readonly Regex Person=new Regex(@"(?:^|[\s，,。；;：:、]|由|请)(?<n>(?:欧阳|司马|诸葛|上官|["+Surnames+@"])[\u3400-\u9fff]{1,2}?)(?<r>"+Roles+@")(?=$|[\s，,。；;、（(]|负责|确认|表示|提出|安排|要求|审核|介绍)");
    const string NamePattern=@"(?:欧阳|司马|诸葛|上官|["+Surnames+@"])[\u3400-\u9fff]{1,2}?";
    const string Department=@"[\u3400-\u9fffA-Za-z0-9]{1,10}(?:部|车间|中心|科室)";
    static readonly Regex Appointment=new Regex(@"(?:^|[\s，,；;：:]|由)(?<n>"+NamePattern+@")(?:担任|任职于|出任|任)(?:(?<u>"+Department+@"))?(?<r>"+Roles+@")(?=$|[\s，,；;（(])");
    static readonly Regex RoleFirst=new Regex(@"(?:^|[\s，,；;：:]|由|请)(?:(?<u>"+Department+@"))?(?<r>"+Roles+@")\s*(?<n>"+NamePattern+@")(?=$|[\s，,；;（(]|负责|确认|表示|提出|安排|要求|审核|介绍)");
    static readonly Regex PersonAlias=new Regex(@"^\s*[，,（(]\s*(?:会上称|会上叫|内部称|简称|别称)(?:为)?\s*[：:]?\s*[“「‘""]?(?<a>[\u3400-\u9fffA-Za-z0-9·_-]{1,16})[”」’""]?(?=$|[\s）)，,；;])");
    static readonly Regex QuotedEntity=new Regex(@"(?<k>品牌|产品|商品|部门|型号)(?:名(?:称)?)?(?:为|是|叫作|叫做)?\s*[“「‘《""](?<n>[^”」’》""\r\n]{1,65})[”」’》""]");
    static readonly Regex ReverseAlias=new Regex(@"[“「‘""](?<a>[^”」’""]{1,32})[”」’""]\s*(?:是|为)\s*[“「‘""](?<n>[^”」’""]{2,65})[”」’""]的(?:简称|别称|俗称)");
    static readonly Regex NamedUnit=new Regex(@"(?:^|由|请|[\s，,；;：:])(?<u>"+Department+@")(?=负责|牵头|组织|提交|复核|确认|配合)");
    static bool Clean(string s){return !string.IsNullOrWhiteSpace(s)&&s.Length<=80&&!Regex.IsMatch(s,@"^(?:[-—/\\]+|无|暂无|不详|待定|同上|N/A|NULL|合计|小计)$",RegexOptions.IgnoreCase)&&Head(s)=="";}
    static string Get(Dictionary<string,string> d,string k){string x;return d.TryGetValue(k,out x)?x:"";}
    static string Kind(string value){if(Types.ContainsKey(value))return value;
        if(Regex.IsMatch(value,"人|职工|员工|person",RegexOptions.IgnoreCase))return "人员";
        if(Regex.IsMatch(value,"部门|组织|车间|department",RegexOptions.IgnoreCase))return "部门";
        if(Regex.IsMatch(value,"产品|商品|product",RegexOptions.IgnoreCase))return "产品";
        if(Regex.IsMatch(value,"品牌|brand",RegexOptions.IgnoreCase))return "品牌";
        return "术语";
    }
    internal static string[] SplitAliases(string a){return Regex.Split(a??"",@"[、，,；;|/\r\n]+").Select(Norm).Where(Clean).Distinct().ToArray();}
    static IEnumerable<Candidate> Fields(Dictionary<string,string>d){
        string[] slots={"canonical","name","product","brand","unit","model"};string primary=slots.FirstOrDefault(k=>Clean(Get(d,k)));
        foreach(var k in slots){
            string full=Get(d,k);if(!Clean(full))continue;string role=Get(d,"role"),unit=Get(d,"unit");
            string n=Norm(full).TrimEnd('（','(').Trim(),alias=Get(d,k+"Alias");var m=AliasForm.Match(n);
            if(m.Success){n=Norm(m.Groups["full"].Value);alias+="、"+m.Groups["short"].Value;}
            if(k==primary)alias+="、"+Get(d,"alias").TrimEnd('）',')');
            if(k=="name"&&Clean(role)&&!n.EndsWith(role,StringComparison.Ordinal))n+=role;
            string type=k=="name"?"人员":k=="unit"?"部门":k=="product"?"产品":k=="brand"?"品牌":k=="model"?"型号":Kind(Get(d,"type"));
            if(!Clean(n))continue;
            yield return new Candidate{Kind=type,Canonical=n,Aliases=string.Join("、",SplitAliases(alias).Where(a=>a!=n)),Name=k=="name"?Norm(full):"",Role=k=="name"?role:"",Unit=k=="name"?unit:""};
        }
    }
    static IEnumerable<Candidate> Prose(string raw){
        foreach(var sentence in Regex.Split(raw,@"[。\r\n]+")){
            var found=LabelPattern.Value.Matches(sentence);var d=new Dictionary<string,string>();
            for(int i=0;i<found.Count;i++){var m=found[i];int from=m.Index+m.Length,to=i+1<found.Count?found[i+1].Index:sentence.Length;
                string key=Head(m.Groups["k"].Value);string value=sentence.Substring(from,to-from).Trim().TrimEnd('；',';',',','，','、','|').Trim();
                value=Regex.Split(value,@"[；;]|[，,]\s*(?:由|需|本|已|请|负责|用于)")[0];if(!d.ContainsKey(key))d[key]=Norm(value);}
            if(d.Keys.Any(k=>k=="canonical"||k=="name"||k=="brand"||k=="product"||k=="unit"||k=="model")){
                foreach(var c in Fields(d))yield return c;continue;
            }
            foreach(Match m in QuotedEntity.Matches(sentence)){
                var alias=PersonAlias.Match(sentence.Substring(m.Index+m.Length));string k=m.Groups["k"].Value;
                yield return new Candidate{Kind=k=="商品"?"产品":k,Canonical=m.Groups["n"].Value,Aliases=alias.Success?alias.Groups["a"].Value:""};
            }
            foreach(Match m in ReverseAlias.Matches(sentence))yield return new Candidate{Kind="术语",Canonical=m.Groups["n"].Value,Aliases=m.Groups["a"].Value};
            foreach(Match m in NamedUnit.Matches(sentence))yield return new Candidate{Kind="部门",Canonical=m.Groups["u"].Value.TrimStart('由','请'),Aliases=""};
            foreach(Match m in ProseAlias.Matches(sentence)){
                if(Appointment.IsMatch(sentence)||RoleFirst.IsMatch(sentence)||Person.IsMatch(sentence)||QuotedEntity.IsMatch(sentence))continue;
                string full=Norm(m.Groups["n"].Value);string type=sentence.Contains("品牌")?"品牌":sentence.Contains("产品")?"产品":Regex.IsMatch(full,@"部|车间|中心")?"部门":"术语";
                if(Clean(full))yield return new Candidate{Kind=type,Canonical=full,Aliases=m.Groups["a"].Value};
            }
            foreach(var expr in new[]{Person,Appointment,RoleFirst})foreach(Match m in expr.Matches(sentence)){
                var name=m.Groups["n"].Value;var role=m.Groups["r"].Value;var unit=m.Groups["u"].Value;
                var alias=PersonAlias.Match(sentence.Substring(m.Index+m.Length));
                yield return new Candidate{Kind="人员",Canonical=name+role,Aliases=alias.Success?alias.Groups["a"].Value:"",Name=name,Role=role,Unit=unit};
                if(unit.Length>0)yield return new Candidate{Kind="部门",Canonical=unit,Aliases=""};
            }
            var arrow=Regex.Match(sentence,@"^\s*([^：:→=]{1,24}?)\s*(?:→|=>|->)\s*([^。，,；;]{2,60})\s*$");
            if(arrow.Success)yield return new Candidate{Kind="术语",Canonical=Norm(arrow.Groups[2].Value),Aliases=Norm(arrow.Groups[1].Value)};
        }
    }
    static List<Candidate> FromFile(string path,string relative,CancellationToken ct,out bool hasText){
        var rows=new List<Candidate>();var headers=new Dictionary<string,string[]>();hasText=false;
        foreach(var line in FolderDocuments.Read(path,ct)){ct.ThrowIfCancellationRequested();if(string.IsNullOrWhiteSpace(line.Text))continue;
            hasText=true;IEnumerable<Candidate> items=null;string evidence=line.Text;
            if(line.Cells!=null){
                var names=line.Cells.Select(Head).ToArray();
                if(names.Length>=2&&names.Length%2==0&&Enumerable.Range(0,names.Length/2).All(i=>names[2*i]!=""&&names[2*i+1]=="")){
                    var fields=new Dictionary<string,string>();for(int i=0;i<names.Length;i+=2)fields[names[i]]=Norm(line.Cells[i+1]);items=Fields(fields);
                }else if(names.Any(k=>new[]{"name","unit","brand","model","canonical","product"}.Contains(k))&&names.Count(k=>k!="")>=Math.Min(2,names.Length)){
                    headers[line.Part]=names;continue;
                }
                string[] keys;if(items==null&&headers.TryGetValue(line.Part,out keys)){
                    var d=new Dictionary<string,string>();var used=new List<string>();for(int i=0;i<Math.Min(line.Cells.Length,keys.Length);i++)if(keys[i]!=""&&!d.ContainsKey(keys[i])){d[keys[i]]=Norm(line.Cells[i]);used.Add(line.Cells[i]);}
                    evidence=string.Join(" | ",used);
                    items=Fields(d);
                }
            }
            foreach(var c in items??Prose(line.Text)){
                c.Source=relative+" · "+line.Location;c.FilePath=path;c.Location=line.Location;c.Quote=evidence.Length>540?evidence.Substring(0,540)+"…":evidence;
                c.Pick=true;rows.Add(c);
            }
        }
        return rows;
    }
    public static ScanReport Scan(string root,CancellationToken ct,Action<string> progress){
        var report=new ScanReport();var dirs=new Stack<string>();root=Path.GetFullPath(root);dirs.Push(root);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while(dirs.Count>0){ct.ThrowIfCancellationRequested();string folder=dirs.Pop();string[] entries;
            try{entries=Directory.GetFileSystemEntries(folder);Array.Sort(entries,StringComparer.OrdinalIgnoreCase);}
            catch(Exception e){report.Failed++;report.Details.Add(folder+" · "+e.Message);continue;}
            foreach(var path in entries){ct.ThrowIfCancellationRequested();string relative=path.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length).TrimStart(Path.DirectorySeparatorChar);
                try{var attr=File.GetAttributes(path);if((attr&(FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))!=0||Path.GetFileName(path).StartsWith("~$")){report.Ignored++;continue;}
                    if((attr&FileAttributes.Directory)!=0){dirs.Push(path);continue;}
                    if(!FolderDocuments.Supported.Contains(Path.GetExtension(path))){report.Ignored++;report.Details.Add(relative+" · 格式未支持");continue;}
                    progress(relative);bool any;var found=FromFile(path,relative,ct,out any);report.Read++;
                    foreach(var c in found){string key=c.Kind+"\t"+c.Canonical+"\t"+c.Aliases+"\t"+c.Source;if(seen.Add(key))report.Rows.Add(c);}
                    report.Details.Add(relative+" · "+(found.Count>0?found.Count+" 个候选":any?"未找到有明确线索的词条":"未读取到文字（可能是扫描件或图片）"));
                }catch(OperationCanceledException){throw;}catch(Exception e){report.Failed++;report.Details.Add(relative+" · "+e.Message);}
            }
        }
        return report;
    }
 }
}
