using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Documents;
using System.Windows.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

[assembly: AssemblyFileVersion("1.3.0.0")]
[assembly: AssemblyInformationalVersion("1.3.0")]
namespace MeetingDesk {
 internal sealed class Workspace {
    public List<Segment> segments{get;set;}public string report{get;set;}public string source{get;set;}
 }
 internal static class Program{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr hwnd,int cmd);
    [STAThread]public static int Main(string[] args){
#if PORTABLE
        try{Bundle.Initialize();}catch(Exception ex){
            if(args.Length>0&&args[0]=="--mcp")Console.Error.WriteLine(ex.Message);else MessageBox.Show(ex.Message,"听记组件加载失败");
            return 1;
        }
#endif
        if(args.Length>0&&args[0]=="--mcp"){Mcp.Serve();return 0;}
        bool first;using(var mutex=new Mutex(true,@"Local\MeetingDesk.UI.1",out first)){
           if(!first){var h=FindWindow(null,"听记 · 会议工作台");if(h!=IntPtr.Zero){ShowWindow(h,9);SetForegroundWindow(h);}return 0;}
           try{var app=new Application();var shell=new Shell(args);app.Run(shell.W);return 0;}
           catch(Exception e){MessageBox.Show(e.GetBaseException().Message,"听记启动失败");return 1;}
        }
    }
 }
 internal sealed class Shell{
    public Window W;T F<T>(string key) where T:class{return W.FindName(key) as T;}
    Button B(string key){return F<Button>(key);}TextBox Box(string key){return F<TextBox>(key);}
    void Label(string key,string value){F<TextBlock>(key).Text=value;}
    static Brush Color(string value){return (SolidColorBrush)new BrushConverter().ConvertFromString(value);}
    readonly List<Segment> parts=new List<Segment>();readonly Stopwatch clock=new Stopwatch();
    readonly DispatcherTimer ticker=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
    readonly string restore=Path.Combine(Data.Home,"workspace.json");
    CancellationTokenSource stop,abort;string source="",mode="",draft="",state="idle",lastSaved="",lastLive="";
    readonly List<int> deviceIds=new List<int>();
    Window overlay;TextBlock floatingText;
    double draftStart;bool dirty,closing,liveRun,suppress;DateTime liveSaved=DateTime.MinValue;
    public Shell(string[] args){
        using(var x=Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml"))W=(Window)XamlReader.Load(x);
        foreach(var k in new[]{"Live","Summary","Settings"}){string page=k;B("Nav"+k).Click+=(s,e)=>Page(page);}
        Click("StartMic",()=>{RefreshDevices();int idx=F<ComboBox>("Devices").SelectedIndex;if(idx<0)return;
            int id=deviceIds[idx];if(id==-2){var picker=new OpenFileDialog{Filter="录音|*.m4a;*.mp3;*.wav;*.aac;*.mp4;*.wma|所有文件|*.*"};if(picker.ShowDialog(W)==true)Begin("replay",picker.FileName);}
            else Begin(id==-1?"speaker":"mic",null);});Click("Demo",()=>Begin("demo",Path.Combine(Audio.Root,"example.m4a")));
        Click("Import",()=>{var f=new OpenFileDialog{Filter="录音|*.m4a;*.mp3;*.wav;*.aac;*.mp4;*.wma|所有文件|*.*"};if(f.ShowDialog(W)==true)Begin("file",f.FileName);});
        Click("Stop",()=>{if(stop!=null){stop.Cancel();B("Stop").IsEnabled=false;State("stopping","正在整理最后一段…");}});
        Click("SaveText",()=>Export(Data.Text(parts),"逐字稿",".txt"));Click("ToSummary",()=>{Page("Summary");Generate();});
        Click("Float",ToggleOverlay);
        Click("Paste",()=>{if(!Clipboard.ContainsText())throw new ArgumentException("请先从 ima 或文档复制逐字稿。");ImportText(Clipboard.GetText(),"粘贴的逐字稿");});
        Click("ReadText",()=>{var f=new OpenFileDialog{Filter="会议文本|*.txt;*.md;*.srt;*.vtt|所有文件|*.*"};if(f.ShowDialog(W)==true)ImportText(File.ReadAllText(f.FileName),Path.GetFileName(f.FileName));});
        Click("Generate",Generate);Click("CopyReport",()=>{Clipboard.SetText(Box("Report").Text);Label("SummaryInfo","纪要已复制。");});
        Click("EditReport",()=>Preview(Box("Report").Visibility==Visibility.Visible));
        Click("SaveReport",()=>Export(Box("Report").Text,"会议纪要",".md"));
        Click("ReloadTerms",ShowTerms);
        Click("ImportFolder",()=>{new FolderImportWindow(W).Show();ShowTerms();});
        Click("CopyConfig",()=>{var config=new{mcpServers=new Dictionary<string,object>{{"meeting-desk",new{command=Assembly.GetExecutingAssembly().Location,args=new[]{"--mcp"}}}}};
             Clipboard.SetText(Data.Json().Serialize(config));Label("ConnectStatus","本机启动配置已复制。");});
        Click("CopyPrompt",()=>{Clipboard.SetText(Minutes.Prompt);Label("ConnectStatus","领导稿提示词已复制。");});
        Box("Report").TextChanged+=(s,e)=>{if(!suppress){dirty=true;Buttons();}};
        RefreshDevices();F<ComboBox>("Devices").DropDownOpened+=(s,e)=>{if(stop==null)RefreshDevices();};
        Click("ManageModel",()=>ManageModel());Click("GetModel",()=>ManageModel());
        Label("EngineNote","正在检查语音模型…");
        ticker.Tick+=(s,e)=>{Label("Elapsed",Segment.Clock(clock.Elapsed.TotalSeconds));if(liveRun)SaveLive(false);};
        W.Closing+=(s,e)=>{if(stop!=null){e.Cancel=true;closing=true;stop.Cancel();State("stopping","正在结束任务…");}else{if(overlay!=null)overlay.Close();Persist();}};
        W.Loaded+=async(s,e)=>{try{LoadWorkspace();var active=ModelStore.Active();string path=await Task.Run(()=>ModelStore.Find(active));if(active==ModelStore.Active())SetModelState(active,path);if(args.Length>0&&args[0]=="--demo")Begin("demo",Path.Combine(Audio.Root,"example.m4a"));
             else if(args.Length==2&&args[0]=="--open")Begin("file",args[1]);}catch(Exception ex){Alert(ex.Message);}};
        Page("Live");Buttons();
    }
    void Click(string name,Action a){B(name).Click+=(s,e)=>{try{a();}catch(Exception ex){Alert(ex.GetBaseException().Message);}};}
    void Alert(string msg){MessageBox.Show(W,msg,"听记",MessageBoxButton.OK,MessageBoxImage.Information);}
    void SetModelState(AsrModel model,string path){Label("EngineNote",path==null?"语音模型待下载":model.Name+"  /  "+model.Backend.ToUpperInvariant());B("GetModel").Visibility=path==null?Visibility.Visible:Visibility.Collapsed;}
    bool ManageModel(){new ModelDialog(W).ShowDialog();var model=ModelStore.Active();string path=ModelStore.Find(model);SetModelState(model,path);return path!=null;}
    void ToggleOverlay(){
        if(overlay!=null){overlay.Close();return;}
        var wa=SystemParameters.WorkArea;
        overlay=new Window{Title="听记 · 悬浮字幕",Width=Math.Min(780,wa.Width-32),Height=130,WindowStyle=WindowStyle.ToolWindow,
            ResizeMode=ResizeMode.CanResizeWithGrip,MinWidth=270,MinHeight=94,ShowInTaskbar=false,Topmost=true,Background=Color("#16392E"),
            ShowActivated=false,FontFamily=W.FontFamily};
        overlay.Left=wa.Left+(wa.Width-overlay.Width)/2;overlay.Top=wa.Bottom-overlay.Height-30;
        floatingText=new TextBlock{Margin=new Thickness(18,9,18,11),FontSize=22,Foreground=Brushes.White,
            VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis};
        overlay.Content=floatingText;overlay.Closed+=(s,e)=>{overlay=null;floatingText=null;B("Float").Content="悬浮字幕";};
        B("Float").Content="关闭悬浮";RenderOverlay();overlay.Show();
    }
    void RenderOverlay(){if(floatingText==null)return;string line=draft.Length>0?draft:parts.Count>0?parts.Last().text:"正在等待字幕…";
        floatingText.Text=line.Length>54?"…"+line.Substring(line.Length-54):line;}
    void RefreshDevices(){
        var combo=F<ComboBox>("Devices");string old=combo.SelectedItem as string;var names=Audio.Devices().ToList();deviceIds.Clear();
        for(int i=0;i<names.Count;i++)deviceIds.Add(i);
        if(Audio.HasSpeaker()){names.Add("电脑播放的声音");deviceIds.Add(-1);}
        names.Add("录音文件（原速）");deviceIds.Add(-2);combo.ItemsSource=names;
        combo.SelectedIndex=old!=null&&names.Contains(old)?names.IndexOf(old):0;
    }
    void Preview(bool show){
        Box("Report").Visibility=show?Visibility.Collapsed:Visibility.Visible;
        var view=F<FlowDocumentScrollViewer>("ReportPreview");view.Visibility=show?Visibility.Visible:Visibility.Collapsed;B("EditReport").Content=show?"编辑":"完成编辑";
        if(!show){Box("Report").Focus();return;}
        var doc=new FlowDocument{PagePadding=new Thickness(0,0,8,6),FontFamily=W.FontFamily,FontSize=14,Foreground=Color("#263F35")};
        foreach(var raw in Box("Report").Text.Split('\n')){
            var line=raw.Trim();if(line.Length==0||line.StartsWith("# "))continue;
            var p=new Paragraph{Margin=new Thickness(0,0,0,4)};
            if(line.StartsWith("## ")){p.Margin=new Thickness(0,11,0,5);p.Inlines.Add(new Run(line.Substring(3)){FontSize=16,FontWeight=FontWeights.Bold,Foreground=Color("#17644F")});}
            else{p.Margin=new Thickness(0,1,0,5);string content=line.TrimStart('-',' ');int tag=content.LastIndexOf("  [",StringComparison.Ordinal);
                p.Inlines.Add(new Run("•  "));p.Inlines.Add(new Run(tag>=0?content.Substring(0,tag):content));
                if(tag>=0)p.Inlines.Add(new Run(content.Substring(tag)){FontSize=12,Foreground=Color("#5F796D")});}
            doc.Blocks.Add(p);
        }
        view.Document=doc;
    }
    void Page(string active){
        foreach(string k in new[]{"Live","Summary","Settings"}){F<Grid>(k+"Page").Visibility=k==active?Visibility.Visible:Visibility.Collapsed;B("Nav"+k).Background=Color(k==active?"#36594B":"#173A32");}
        if(active=="Settings")ShowTerms();
    }
    void ShowTerms(){try{Box("TermsBody").Text=Terms.Load().Display();}catch(Exception e){Box("TermsBody").Text="读取词库失败。\r\n"+e.Message;}}
    void Buttons(){
        bool free=stop==null,have=parts.Count>0;
        foreach(string k in new[]{"Demo","Import","Paste","ReadText"})B(k).IsEnabled=free;
        var devices=F<ComboBox>("Devices");B("StartMic").IsEnabled=free;devices.IsEnabled=free;
        B("Stop").Visibility=free?Visibility.Collapsed:Visibility.Visible;B("Stop").IsEnabled=!free;
        foreach(string k in new[]{"ToSummary","Generate","SaveText"})B(k).IsEnabled=free&&have;
        foreach(string k in new[]{"SaveReport","CopyReport"})B(k).IsEnabled=Box("Report").Text.Trim().Length>0;
    }
    bool ReplaceOK(){return !dirty||MessageBox.Show(W,"开始新记录会替换当前工作区里的草稿。继续吗？","听记",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;}
    void Clear(string name){
        parts.Clear();draft="";source=name;suppress=true;Box("Report").Clear();suppress=false;dirty=false;lastSaved="";
        Label("SummaryInfo","来源 · "+source);Label("Elapsed","00:00");Box("Transcript").Clear();
    }
    void LoadWorkspace(){
        if(File.Exists(restore)){var old=Data.Json().Deserialize<Workspace>(Data.ReadShared(restore));
            if(old!=null&&old.segments!=null&&old.segments.Count>0){source=old.source;parts.AddRange(old.segments);suppress=true;Box("Report").Text=old.report??"";suppress=false;
                Label("SummaryInfo","来源 · "+source);State("done","最近一次记录");Label("JobInfo",source+"  ·  "+parts.Count+" 段");Render();Preview(true);Buttons();}}
    }
    void Persist(){
        if(parts.Count==0)return;var val=Data.Json().Serialize(new Workspace{segments=parts,report=Box("Report").Text,source=source});
        if(val==lastSaved)return;Data.Save(restore,val);lastSaved=val;
    }
    void SaveLive(bool force){
        if(!liveRun)return;if(!force&&(DateTime.UtcNow-liveSaved).TotalSeconds<0.8)return;
        string sig=state+"/"+parts.Count+"/"+draft;if(!force&&sig==lastLive)return;
        Data.Save(Data.LiveFile,Data.Json().Serialize(new{state=state,pid=Process.GetCurrentProcess().Id,updated=DateTime.UtcNow.ToString("o"),source=source,segments=parts,partial=draft,partial_start=draftStart}));
        lastLive=sig;liveSaved=DateTime.UtcNow;
    }
    void State(string key,string label){
        state=key;Label("LiveState",label);F<System.Windows.Shapes.Ellipse>("LiveDot").Fill=Color(key=="listening"?"#169363":key=="error"?"#B14E3C":key=="loading"||key=="stopping"?"#BF8E36":"#779689");
    }
    void Render(){var t=Box("Transcript");string done=Data.Text(parts);
        t.Text=done+(draft.Length>0?(done.Length>0?"\r\n\r\n":"")+"["+Segment.Clock(draftStart)+"]  "+draft:"");t.ScrollToEnd();RenderOverlay();}
    void Push(Action a){W.Dispatcher.BeginInvoke(a,DispatcherPriority.Normal);}
    async void Begin(string kind,string path){
        if(stop!=null)return;
        var model=ModelStore.Active();
        if(ModelStore.Find(model)==null){if(!ManageModel())return;model=ModelStore.Active();}
        if(!ReplaceOK())return;try{
            if(path!=null&&!File.Exists(path))throw new FileNotFoundException("找不到音频。",path);
            string name=kind=="mic"?"麦克风":kind=="speaker"?"电脑播放的声音":kind=="demo"?"示例会议（原速回放）":Path.GetFileName(path);
            Clear(name);Page("Live");mode=kind;liveRun=kind!="file";stop=new CancellationTokenSource();abort=new CancellationTokenSource();
            var ct=stop.Token;var kill=abort.Token;int index=deviceIds[F<ComboBox>("Devices").SelectedIndex];
            Buttons();State("loading",liveRun?"正在加载字幕模型…":"正在转写录音…");Label("JobInfo",name);SaveLive(true);
            if(liveRun){
                await Task.Run(()=>Audio.Live(model,path,index,(t,v)=>Push(()=>{draftStart=t;draft=v;Render();}),
                    seg=>Push(()=>{if(seg.text.Length>0)parts.Add(seg);draft="";Render();Persist();SaveLive(true);}),
                    ()=>Push(()=>{if(!ct.IsCancellationRequested)State("listening",kind=="demo"?"示例会议 · 实时字幕":"正在听写");clock.Restart();ticker.Start();}),ct,kill));
            }else{
                await Task.Run(()=>Audio.FileText(model,path,(seg,t,p)=>Push(()=>{if(seg.text.Length>0)parts.Add(seg);Render();Label("Elapsed",Segment.Clock(t));Label("JobInfo",name+"  ·  "+p+"%");Persist();}),ct));
            }
            State("done",kind=="file"?"转写完成":"字幕已结束");Label("JobInfo",source+"  ·  "+parts.Count+" 段");
        }catch(OperationCanceledException){State("done","任务已停止");Label("JobInfo","已保留完成的段落。");}
        catch(Exception ex){State("error","任务未完成");Label("JobInfo",ex.GetBaseException().Message);}
        finally{ticker.Stop();clock.Stop();draft="";Render();SaveLive(true);liveRun=false;if(stop!=null)stop.Dispose();if(abort!=null)abort.Dispose();stop=null;abort=null;mode="";
            Persist();dirty=parts.Count>0;Buttons();if(closing)W.Close();}
    }
    void ImportText(string text,string name){
        var segs=Data.Parse(text);if(segs.Count==0)throw new ArgumentException("文本为空。");
        if(!ReplaceOK())return;Clear(name);parts.AddRange(segs);State("done","已导入逐字稿");Label("JobInfo",name+"  ·  "+parts.Count+" 段");Render();Generate();
    }
    void Generate(){if(parts.Count==0)return;
        string report=Minutes.Build(parts,Terms.Load());suppress=true;Box("Report").Text=report;suppress=false;dirty=true;
        Label("SummaryInfo","来源 · "+source+"    /    本地摘录，可编辑并导出");Preview(true);Persist();Buttons();
    }
    void Export(string text,string title,string ext){
        if(string.IsNullOrWhiteSpace(text))return;
        var dialog=new SaveFileDialog{FileName=title+"-"+DateTime.Now.ToString("yyyyMMdd-HHmm"),DefaultExt=ext,
            Filter=ext==".md"?"Markdown|*.md":"文本|*.txt",AddExtension=true};
        if(dialog.ShowDialog(W)==true){Data.Save(dialog.FileName,text);Label(ext==".md"?"SummaryInfo":"JobInfo","已保存至 "+dialog.FileName);}
    }
 }
}
