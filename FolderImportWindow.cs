using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace MeetingDesk {
 internal sealed class FolderImportWindow {
    readonly Window w;
    readonly DataGrid grid;readonly TextBox folder;readonly TextBlock status;
    ScanReport result;CancellationTokenSource active;bool closing,changed;
    T At<T>(string n)where T:class{return (T)(object)w.FindName(n);}
    static string FullPath(string value){return Path.GetFullPath(value.Trim().Trim('"')).TrimEnd(Path.AltDirectorySeparatorChar);}
    public FolderImportWindow(Window parent){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("FolderImport.xaml"))w=(Window)XamlReader.Load(stream);
        w.Owner=parent;grid=At<DataGrid>("Candidates");folder=At<TextBox>("DirectoryBox");status=At<TextBlock>("Stats");
        At<Button>("Browse").Click+=(s,e)=>{using(var picker=new System.Windows.Forms.FolderBrowserDialog{Description="选择需要提取词条的公司资料文件夹",ShowNewFolderButton=false}){
            if(Directory.Exists(folder.Text))picker.SelectedPath=folder.Text;
            var owner=new WinOwner(new System.Windows.Interop.WindowInteropHelper(w).Handle);
            if(picker.ShowDialog(owner)==System.Windows.Forms.DialogResult.OK){folder.Text=picker.SelectedPath;Scan();}
        }};
        At<Button>("Scan").Click+=(s,e)=>{if(active!=null)active.Cancel();else Scan();};
        folder.TextChanged+=(s,e)=>{if(active==null&&result!=null){SetReport(null);status.Text="目录已改变，请重新扫描。";}};
        folder.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter&&active==null){e.Handled=true;Scan();}};
        grid.SelectionChanged+=(s,e)=>{var r=grid.SelectedItem as Candidate;At<TextBox>("Evidence").Text=r==null?"选择一行查看原文。":r.FilePath+" · "+r.Location+"\r\n"+r.Quote;};
        At<Button>("SelectAll").Click+=(s,e)=>Select(true);At<Button>("SelectNone").Click+=(s,e)=>Select(false);
        At<Button>("ImportSelected").Click+=(s,e)=>Save();
        w.Closing+=(s,e)=>{if(active!=null){e.Cancel=true;closing=true;active.Cancel();}};
        SetReport(null);
    }
    sealed class WinOwner:System.Windows.Forms.IWin32Window{public IntPtr Handle{get;private set;}public WinOwner(IntPtr h){Handle=h;}}
    public bool Show(){w.ShowDialog();return changed;}
    void Commit(){grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);}
    void Select(bool v){Commit();foreach(var c in result.Rows)c.Pick=v;grid.Items.Refresh();}
    void SetReport(ScanReport r){
        result=r;grid.ItemsSource=r==null?null:r.Rows;At<ListBox>("Details").ItemsSource=r==null?null:r.Details;
        foreach(string key in new[]{"ImportSelected","SelectAll","SelectNone"})At<Button>(key).IsEnabled=r!=null&&r.Rows.Count>0;
        if(r!=null&&r.Rows.Count>0)grid.SelectedIndex=0;
    }
    async void Scan(){
        if(active!=null)return;string dir;
        try{dir=FullPath(folder.Text);if(string.IsNullOrWhiteSpace(folder.Text)||!Directory.Exists(dir))throw new IOException("请选择存在的文件夹。");}
        catch(Exception ex){status.Text=ex.Message;return;}
        SetReport(null);active=new CancellationTokenSource();var ct=active.Token;At<Button>("Scan").Content="取消扫描";At<Button>("Browse").IsEnabled=false;folder.IsEnabled=false;status.Text="正在读取资料…";
        try{
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var report=await Task.Run(()=>GlossaryImport.Scan(dir,ct,file=>{if(timer.ElapsedMilliseconds<150)return;timer.Restart();w.Dispatcher.BeginInvoke((Action)(()=>{if(active!=null)status.Text="正在读取 "+file;}));}));
            GlossaryMerge.Mark(report.Rows,Terms.Load());SetReport(report);At<TabControl>("Tabs").SelectedIndex=report.Rows.Count>0?0:1;
            status.Text=string.Format("已读取 {0} 份文件，找到 {1} 条候选。跳过 {2} 项，读取失败 {3} 项。",report.Read,report.Rows.Count,report.Ignored,report.Failed);
        }catch(OperationCanceledException){status.Text="扫描已取消。";}catch(Exception ex){status.Text="扫描未完成："+ex.GetBaseException().Message;}
        finally{active.Dispose();active=null;At<Button>("Scan").Content="扫描";At<Button>("Browse").IsEnabled=true;folder.IsEnabled=true;if(closing)w.Close();}
    }
    void Save(){
        Commit();var rows=result.Rows.Where(r=>r.Pick).ToList();if(rows.Count==0){status.Text="请先勾选要导入的词条。";return;}
        try{var count=GlossaryMerge.Save(Data.Glossary,rows);changed|=count.New+count.Aliases+count.Sources>0;
            GlossaryMerge.Mark(result.Rows,Terms.Load());foreach(var r in result.Rows)r.Pick=false;grid.Items.Refresh();status.Text=count.ToString();}
        catch(Exception ex){status.Text="导入未完成："+ex.GetBaseException().Message;}
    }
 }
}
