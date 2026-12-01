using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Threading;

namespace MeetingDesk {
 internal sealed class ImportCounts {
    public int New,Aliases,Sources,Same,Skipped;
    public override string ToString(){return string.Format("新增 {0} 个词条，补充 {1} 个简称、{2} 条出处，{3} 项已存在，{4} 项需单独核对。",New,Aliases,Sources,Same,Skipped);}
 }
 internal static class GlossaryMerge {
    static string Str(Dictionary<string,object> d,string k){object v;return d.TryGetValue(k,out v)?v as string??"":"";}
    static List<object> Items(Dictionary<string,object>d,string key,bool required=false){
        object v;if(!d.TryGetValue(key,out v)){if(required)throw new InvalidDataException("现有词库缺少 "+key+"。");return new List<object>();}
        var a=v as IEnumerable<object>;if(a==null)throw new InvalidDataException("现有词库中的 "+key+" 应为数组。");return a.ToList();
    }
    static Dictionary<string,object> Obj(object x){var o=x as Dictionary<string,object>;if(o==null)throw new InvalidDataException("现有词库包含格式不正确的记录。");return o;}
    static string Snapshot(string path){return File.Exists(path)?Data.ReadShared(path):null;}
    static Dictionary<string,object> Root(string raw){
        if(raw==null)return new Dictionary<string,object>{{"entries",new object[0]},{"relations",new object[0]}};
        return Obj(Data.Json().DeserializeObject(raw));
    }
    public static void Mark(IEnumerable<Candidate> rows,Terms existing){
        var known=new HashSet<string>(existing.entries.Select(x=>x.canonical));
        var owners=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        Action<string,string> add=(a,n)=>{HashSet<string> values;if(!owners.TryGetValue(a,out values)){values=new HashSet<string>();owners.Add(a,values);}values.Add(n);};
        foreach(var e in existing.entries){add(e.canonical,e.canonical);foreach(var a in e.aliases??new List<Alias>())add(a.text,e.canonical);}
        foreach(var r in rows){add(r.Canonical,r.Canonical);foreach(var a in GlossaryImport.SplitAliases(r.Aliases))add(a,r.Canonical);}
        foreach(var r in rows)r.Status=GlossaryImport.SplitAliases(r.Aliases).Any(a=>owners[a].Count>1)?"简称有重名":known.Contains(r.Canonical)?"已有同名词条":"新词条";
    }
    public static ImportCounts Save(string path,IEnumerable<Candidate> selected){
        var rows=selected.ToList();if(rows.Any(r=>string.IsNullOrWhiteSpace(r.Canonical)||r.Canonical.Trim().Length>80))throw new InvalidDataException("正式名称应为 1 至 80 个字符。");
        using(var guard=new Mutex(false,@"Local\MeetingDesk.Glossary.Import")){
            try{if(!guard.WaitOne(10000))throw new IOException("词库正被其他窗口写入，请稍后重试。");}catch(AbandonedMutexException){}
            try{
                for(int attempt=0;attempt<3;attempt++){
                    var raw=Snapshot(path);var root=Root(raw);var entries=Items(root,"entries",true);var count=new ImportCounts();
                    var byName=entries.Select(Obj).GroupBy(e=>Str(e,"canonical")).ToDictionary(g=>g.Key,g=>g.ToList());
                    var owners=new Dictionary<string,HashSet<string>>();
                    Action<string,string> register=(word,name)=>{HashSet<string> set;if(!owners.TryGetValue(word,out set))owners[word]=set=new HashSet<string>();set.Add(name);};
                    foreach(var entry in entries.Select(Obj)){
                        string name=Str(entry,"canonical");register(name,name);foreach(var a in Items(entry,"aliases").Select(Obj))register(Str(a,"text"),name);}
                    foreach(var c in rows){string name=c.Canonical.Trim();register(name,name);foreach(var a in GlossaryImport.SplitAliases(c.Aliases))register(a,name);}
                    foreach(var c in rows){
                        string name=c.Canonical.Trim(),type=GlossaryImport.Types[c.Kind];List<Dictionary<string,object>> matches;
                        if(!byName.TryGetValue(name,out matches))byName[name]=matches=new List<Dictionary<string,object>>();
                        var applicable=matches.Where(e=>string.IsNullOrWhiteSpace(Str(e,"scope"))&&string.IsNullOrWhiteSpace(Str(e,"valid_from"))&&string.IsNullOrWhiteSpace(Str(e,"valid_to"))
                            &&(Str(e,"type")==""||type=="term"||Str(e,"type")==type)
                            &&(string.IsNullOrEmpty(c.Unit)||Str(e,"unit")==""||Str(e,"unit")==c.Unit)).ToList();
                        Dictionary<string,object> e1;bool changed=false;
                        if(matches.Count==0){
                            e1=new Dictionary<string,object>{{"id","folder-"+Guid.NewGuid().ToString("N")},{"type",type},{"canonical",name},{"source",c.Source},{"quote",c.Quote},{"aliases",new object[0]}};
                            if(!string.IsNullOrWhiteSpace(c.Name))e1["name"]=c.Name;if(!string.IsNullOrWhiteSpace(c.Role))e1["role"]=c.Role;if(!string.IsNullOrWhiteSpace(c.Unit))e1["unit"]=c.Unit;
                            entries.Add(e1);matches.Add(e1);count.New++;changed=true;
                        }else if(applicable.Count==1&&matches.Count==1)e1=applicable[0];
                        else{count.Skipped++;continue;}
                        var aliases=Items(e1,"aliases");var current=new HashSet<string>(aliases.Select(a=>Str(Obj(a),"text")));
                        foreach(var a in GlossaryImport.SplitAliases(c.Aliases).Where(a=>a!=name&&current.Add(a))){
                            aliases.Add(new Dictionary<string,object>{{"text",a},{"mode",c.Auto&&owners[a].Count==1?"auto":"review"},{"source",c.Source}});
                            count.Aliases++;changed=true;
                        }
                        e1["aliases"]=aliases;
                        var evidence=Items(e1,"import_evidence");
                        if(!evidence.Select(Obj).Any(s=>string.Equals(Str(s,"file"),c.FilePath,StringComparison.OrdinalIgnoreCase)&&Str(s,"location")==c.Location&&Str(s,"quote")==c.Quote)){
                            evidence.Add(new Dictionary<string,object>{{"file",c.FilePath},{"location",c.Location},{"quote",c.Quote}});
                            e1["import_evidence"]=evidence;count.Sources++;changed=true;
                        }
                        if(!changed)count.Same++;
                    }
                    if(Snapshot(path)!=raw)continue;
                    if(count.New+count.Aliases+count.Sources>0){root["entries"]=entries;Data.Save(path,Data.Json().Serialize(root));}
                    return count;
                }
                throw new IOException("词库在导入期间已发生变化，请重新读取后再导入。");
            }finally{guard.ReleaseMutex();}
        }
    }
 }
}
