using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;

namespace MeetingDesk {
 internal sealed class DocLine {
    public string Part,Location,Text;public string[] Cells;
    public DocLine(string part,string loc,string text,string[] cells=null){Part=part;Location=loc;Text=text;Cells=cells;}
 }
 internal static class FolderDocuments {
    public const string Formats="DOCX、XLSX、PPTX、文字型 PDF、CSV、TSV、TXT、Markdown";
    public static readonly HashSet<string> Supported=new HashSet<string>(".docx .xlsx .pptx .pdf .csv .tsv .txt .md .markdown".Split(' '),StringComparer.OrdinalIgnoreCase);
    static XDocument Xml(ZipArchive z,string path){
        var entry=z.GetEntry(path);if(entry==null)throw new InvalidDataException("文档缺少 "+path);
        using(var s=entry.Open())using(var reader=XmlReader.Create(s,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=64000000}))return XDocument.Load(reader);
    }
    static IEnumerable<XElement> Desc(XContainer doc,string k){return doc.Descendants().Where(v=>v.Name.LocalName==k);}
    static string Att(XElement e,string n){return (string)e.Attributes().FirstOrDefault(v=>v.Name.LocalName==n)??"";}
    static string Runs(XElement e){return string.Concat(Desc(e,"t").Select(x=>x.Value));}
    static IEnumerable<DocLine> Word(ZipArchive z,CancellationToken ct){
        var body=Desc(Xml(z,"word/document.xml"),"body").First();int p=0,table=0;
        foreach(var child in body.Elements()){ct.ThrowIfCancellationRequested();
            if(child.Name.LocalName=="tbl"){
                table++;int row=0;
                foreach(var tr in child.Elements().Where(e=>e.Name.LocalName=="tr")){
                    ct.ThrowIfCancellationRequested();row++;var cells=tr.Elements().Where(e=>e.Name.LocalName=="tc").Select(e=>string.Join(" ",Desc(e,"p").Select(Runs))).ToArray();
                    yield return new DocLine("表"+table,"表 "+table+" / 行 "+row,string.Join(" | ",cells),cells);}
            }else foreach(var para in child.DescendantsAndSelf().Where(e=>e.Name.LocalName=="p")){p++;yield return new DocLine("正文","段 "+p,Runs(para));}
        }
    }
    static string ResolvePart(string parent,string child){
        return Uri.UnescapeDataString(new Uri(new Uri("http://package/"+parent),child).AbsolutePath.TrimStart('/'));
    }
    static int Column(string cell){int n=0;foreach(char ch in cell.ToUpperInvariant()){if(ch<'A'||ch>'Z')break;n=n*26+ch-'A'+1;}return n-1;}
    static IEnumerable<DocLine> Excel(ZipArchive z,CancellationToken ct){
        string[] shared=z.GetEntry("xl/sharedStrings.xml")==null?new string[0]:Desc(Xml(z,"xl/sharedStrings.xml"),"si").Select(Runs).ToArray();
        var links=Desc(Xml(z,"xl/_rels/workbook.xml.rels"),"Relationship").Where(e=>Att(e,"TargetMode")!="External").ToDictionary(e=>Att(e,"Id"),e=>ResolvePart("xl/workbook.xml",Att(e,"Target")));
        foreach(var sheet in Desc(Xml(z,"xl/workbook.xml"),"sheet")){
            ct.ThrowIfCancellationRequested();string path;if(!links.TryGetValue(Att(sheet,"id"),out path))continue;
            string sheetName=Att(sheet,"name");int seq=0;
            foreach(var row in Desc(Xml(z,path),"row")){
                ct.ThrowIfCancellationRequested();seq++;var cells=new List<string>();
                foreach(var cell in row.Elements().Where(e=>e.Name.LocalName=="c")){
                    int col=Column(Att(cell,"r"));if(col<0)col=cells.Count;if(col>16383)continue;
                    while(cells.Count<=col)cells.Add("");
                    string value=Desc(cell,"v").Select(e=>e.Value).FirstOrDefault()??"";int index;
                    if(Att(cell,"t")=="s"&&int.TryParse(value,out index)&&index>=0&&index<shared.Length)value=shared[index];
                    if(Att(cell,"t")=="inlineStr")value=Runs(cell);cells[col]=value;
                }
                string number=Att(row,"r");yield return new DocLine(sheetName,sheetName+" / 行 "+(number==""?seq.ToString():number),string.Join(" | ",cells),cells.ToArray());
            }
        }
    }
    static IEnumerable<DocLine> Slides(ZipArchive z,CancellationToken ct){
        var links=Desc(Xml(z,"ppt/_rels/presentation.xml.rels"),"Relationship").Where(e=>Att(e,"TargetMode")!="External").ToDictionary(e=>Att(e,"Id"),e=>ResolvePart("ppt/presentation.xml",Att(e,"Target")));
        int page=0;foreach(var slide in Desc(Xml(z,"ppt/presentation.xml"),"sldId")){
            ct.ThrowIfCancellationRequested();page++;var id=slide.Attributes().FirstOrDefault(a=>a.Name.LocalName=="id"&&a.Name.NamespaceName!="");
            string path;if(id==null||!links.TryGetValue(id.Value,out path))continue;
            var doc=Xml(z,path);int part=0;
            foreach(var block in doc.Descendants().Where(e=>e.Name.LocalName=="tbl"||(e.Name.LocalName=="p"&&!e.Ancestors().Any(x=>x.Name.LocalName=="tbl")))){
                ct.ThrowIfCancellationRequested();part++;var label="幻灯片 "+page+" / 块 "+part;
                if(block.Name.LocalName=="p"){yield return new DocLine("幻灯片 "+page,label,Runs(block));continue;}
                int n=0;foreach(var row in block.Elements().Where(e=>e.Name.LocalName=="tr")){
                    n++;var cells=row.Elements().Where(e=>e.Name.LocalName=="tc").Select(Runs).ToArray();yield return new DocLine(label,label+" / 行 "+n,string.Join(" | ",cells),cells);}
            }
        }
    }
    static Encoding TextEncoding(string file,CancellationToken ct){
        try{using(var reader=new StreamReader(file,new UTF8Encoding(false,true),true)){
            var chars=new char[16384];while(reader.Read(chars,0,chars.Length)>0)ct.ThrowIfCancellationRequested();return reader.CurrentEncoding;
        }}catch(DecoderFallbackException){return Encoding.GetEncoding(54936);}
    }
    public static IEnumerable<DocLine> Read(string file,CancellationToken ct){
        string ext=Path.GetExtension(file).ToLowerInvariant();
        if(ext==".pdf"){foreach(var r in PdfText.Read(file,ct))yield return r;yield break;}
        if(ext==".docx"||ext==".xlsx"||ext==".pptx"){
            using(var fs=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var z=new ZipArchive(fs,ZipArchiveMode.Read)){
                foreach(var r in ext==".docx"?Word(z,ct):ext==".xlsx"?Excel(z,ct):Slides(z,ct))yield return r;
            }yield break;
        }
        var encoding=TextEncoding(file,ct);
        if(ext==".csv"||ext==".tsv"){
            using(var parser=new TextFieldParser(file,encoding,true)){
                parser.TextFieldType=FieldType.Delimited;parser.SetDelimiters(ext==".tsv"?"\t":",");parser.HasFieldsEnclosedInQuotes=true;
                while(!parser.EndOfData){ct.ThrowIfCancellationRequested();long n=parser.LineNumber;var cells=parser.ReadFields();yield return new DocLine("表","行 "+n,string.Join(" | ",cells),cells);}
            }yield break;
        }
        using(var sr=new StreamReader(file,encoding,true)){string line;int n=0,table=0;bool prev=false;
            while((line=sr.ReadLine())!=null){ct.ThrowIfCancellationRequested();n++;
                bool tab=line.Contains("\t"),md=!tab&&line.Contains("|");
                var cells=tab?line.Split('\t'):md?line.Trim().Trim('|').Split('|').Select(s=>s.Trim()).ToArray():null;
                if(cells!=null&&!prev)table++;prev=cells!=null;
                if(cells!=null&&cells.All(s=>Regex.IsMatch(s.Trim(),@"^:?-{2,}:?$")))continue;
                yield return new DocLine(prev?"表"+table:"正文","行 "+n,line,cells);
            }
        }
    }
 }

 internal static class PdfText {
    [ComImport,Guid("89BCB740-6119-101A-BCB7-00DD010655AF"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFilter {
        [PreserveSig]int Init(uint flags,uint count,IntPtr props,out uint output);
        [PreserveSig]int GetChunk(out Chunk c);
        [PreserveSig]int GetText(ref uint count,IntPtr buffer);
        [PreserveSig]int GetValue(out IntPtr v);
        [PreserveSig]int BindRegion(IntPtr region,ref Guid id,out IntPtr value);
    }
    [StructLayout(LayoutKind.Sequential)]struct Property {public uint Kind;public IntPtr Value;}
    [StructLayout(LayoutKind.Sequential)]struct Attribute {public Guid Set;public Property Prop;}
    [StructLayout(LayoutKind.Sequential)]struct Chunk {public uint Id,Break,Flags,Locale;public Attribute Attr;public uint Source,Start,Length;}
    [DllImport("query.dll",CharSet=CharSet.Unicode)]static extern int LoadIFilter(string file,IntPtr outer,[MarshalAs(UnmanagedType.Interface)]out IFilter filter);
    [ComImport,Guid("B824B49D-22AC-4161-AC8A-9916E8FA3F7F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInitializeWithStream{void Initialize(System.Runtime.InteropServices.ComTypes.IStream stream,uint mode);}
    [ComImport,Guid("00000109-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPersistStream{void GetClassID(out Guid cls);[PreserveSig]int IsDirty();void Load(System.Runtime.InteropServices.ComTypes.IStream stream);}
    [DllImport("shlwapi.dll",CharSet=CharSet.Unicode)]static extern int SHCreateStreamOnFileEx(string path,uint mode,uint attr,bool create,IntPtr template,out System.Runtime.InteropServices.ComTypes.IStream stream);
    internal static IEnumerable<DocLine> Read(string path,CancellationToken ct){
        IFilter f;int hr=LoadIFilter(path,IntPtr.Zero,out f);System.Runtime.InteropServices.ComTypes.IStream stream=null;
        IntPtr buf=Marshal.AllocHGlobal(8194);
        try{
            if(hr<0||f==null){
                var obj=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("6C337B26-3E38-4F98-813B-FBA18BAB64F5")));f=(IFilter)obj;
                Marshal.ThrowExceptionForHR(SHCreateStreamOnFileEx(path,0x40,0,false,IntPtr.Zero,out stream));
                if(obj is IInitializeWithStream)((IInitializeWithStream)obj).Initialize(stream,0);
                else if(obj is IPersistStream)((IPersistStream)obj).Load(stream);else throw new IOException("Windows PDF 文本筛选器无法读取该文件。");
            }
            uint unused;Marshal.ThrowExceptionForHR(f.Init(1|2|4|8,0,IntPtr.Zero,out unused));Chunk chunk;int seq=0;
            while((hr=f.GetChunk(out chunk))>=0){ct.ThrowIfCancellationRequested();if((chunk.Flags&1)==0)continue;
                seq++;var text=new StringBuilder();int status;do{ct.ThrowIfCancellationRequested();uint n=4096;status=f.GetText(ref n,buf);
                    if(status>=0&&n>0)text.Append(Marshal.PtrToStringUni(buf,(int)n));else break;
                }while(status==0);
                int line=0;foreach(string s in Regex.Split(text.ToString().TrimEnd('\0'),@"[\r\n]+")){line++;if(!string.IsNullOrWhiteSpace(s))yield return new DocLine("PDF","文本块 "+seq+" / 行 "+line,s);}
            }
            if(hr!=unchecked((int)0x80041700))Marshal.ThrowExceptionForHR(hr);
        }finally{Marshal.FreeHGlobal(buf);if(f!=null)Marshal.FinalReleaseComObject(f);if(stream!=null)Marshal.ReleaseComObject(stream);}
    }
 }
}
