using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;

namespace MeetingDesk {
 internal sealed class ModelDialog:Window {
    readonly ComboBox picker=new ComboBox{MinHeight=32,Margin=new Thickness(0,14,0,10)};
    readonly TextBlock description=new TextBlock{TextWrapping=TextWrapping.Wrap};
    readonly TextBlock folder=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,7,0,0)};
    readonly TextBlock status=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,16,0,6)};
    readonly ProgressBar bar=new ProgressBar{Height=8,Minimum=0,Maximum=100};
    readonly Button action=new Button{MinWidth=105,Padding=new Thickness(12,6,12,6),IsEnabled=false};
    CancellationTokenSource pending;
    bool closePending,installed;
    int request;
    AsrModel Selected {get{return (AsrModel)picker.SelectedItem;}}
    public ModelDialog(Window parent){
        Title="听记 · 语音模型";Owner=parent;Width=525;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;FontFamily=parent.FontFamily;FontSize=14;Background=Brushes.White;
        var box=new StackPanel{Margin=new Thickness(26)};Content=box;
        box.Children.Add(new TextBlock{Text="本地语音模型",FontSize=23,FontWeight=FontWeights.Bold});
        AutomationProperties.SetName(picker,"选择语音模型");AutomationProperties.SetAutomationId(picker,"AsrModels");
        AutomationProperties.SetAutomationId(action,"ModelAction");
        picker.ItemsSource=ModelStore.All;box.Children.Add(picker);box.Children.Add(description);box.Children.Add(folder);
        box.Children.Add(status);box.Children.Add(bar);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};
        buttons.Children.Add(action);box.Children.Add(buttons);
        picker.SelectionChanged+=async(s,e)=>await Inspect();
        Loaded+=(s,e)=>picker.SelectedItem=ModelStore.Active();
        action.Click+=async(s,e)=>await Apply();
        Closing+=(s,e)=>{if(pending!=null){e.Cancel=true;closePending=true;pending.Cancel();}else{request++;}};
    }
    async Task Inspect(){
        var model=Selected;if(model==null)return;
        int check=++request;installed=false;action.IsEnabled=false;action.Content="检查中";bar.Value=0;
        description.Text=model.Description;
        folder.Text="下载约 "+Math.Round(model.Size/1000000.0)+" MB  ·  "+ModelStore.DirectoryFor(model);
        status.Text="正在校验本机模型…";
        try{
            var path=await Task.Run(()=>ModelStore.Find(model));
            if(check!=request)return;
            installed=path!=null;
            if(installed)ShowReady(model);
            else{status.Text="下载后即可离线使用，支持断点续传。";action.Content="下载模型";}
            action.IsEnabled=true;
        }catch(Exception e){if(check==request)status.Text=e.GetBaseException().Message;}
    }
    void ShowReady(AsrModel model){
        bool active=ModelStore.Active()==model;
        status.Text=active?"当前使用此模型":"模型已就绪，可用于下一次转写或字幕。";
        action.Content=active?"完成":"使用此模型";bar.Value=100;
    }
    async Task Apply(){
        var model=Selected;
        if(pending!=null){pending.Cancel();action.IsEnabled=false;return;}
        if(installed){
            try{if(ModelStore.Active()!=model)ModelStore.Select(model);DialogResult=true;}
            catch(Exception e){status.Text=e.GetBaseException().Message;}
            return;
        }
        pending=new CancellationTokenSource();var ct=pending.Token;picker.IsEnabled=false;action.Content="暂停下载";
        try{
            await Task.Run(()=>ModelStore.Download(model,(bytes,phase)=>Dispatcher.BeginInvoke((Action)(()=>{
                if(pending==null||ct.IsCancellationRequested||model!=Selected)return;
                bar.Value=bytes*100.0/model.Size;status.Text=phase+"   "+(bytes/1000000)+" / "+(model.Size/1000000)+" MB";
            })),ct));
            installed=true;ShowReady(model);
        }catch(OperationCanceledException){status.Text="下载已暂停，进度已保留。";action.Content="继续下载";}
        catch(Exception e){status.Text=e.GetBaseException().Message;action.Content="重试下载";}
        finally{pending.Dispose();pending=null;action.IsEnabled=true;picker.IsEnabled=true;if(closePending)Close();}
    }
 }
}
