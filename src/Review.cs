using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;

namespace ShiPing
{
    internal sealed class Review
    {
        readonly Sheet sheet;
        readonly Outbox outgoing;
        readonly List<Choice> queue;
        readonly StackPanel rows=new StackPanel();
        readonly TextBlock count=UI.Label("",15,true,"Ink");
        readonly TextBlock hint=UI.Label("",12,false,"Quiet");
        readonly Button join,send,copy,save;
        readonly Action<Shot> remove;
        readonly Dictionary<Shot,BitmapSource> originalThumbs=new Dictionary<Shot,BitmapSource>();
        WindowsShare windows;
        public string Result;
        public bool Successful;
        public Window Window {get{return sheet.Win;}}
        enum ActionKind { Copy, Join, Export, Share }
        public Review(Window parent,Outbox outbox,IEnumerable<Shot> selected,Action<Shot> uncheck)
        {
            outgoing=outbox;
            queue=selected.Select(s=>new Choice(s,false)).ToList();
            remove=uncheck;
            sheet=new Sheet(parent,"发送所选","Send",687,560);
            var body=new DockPanel();
            var summary=new DockPanel{Margin=new Thickness(0,0,0,12)};
            var detail=UI.Label("按列表顺序发送，可更换版本或调整顺序",12,false,"Quiet");
            DockPanel.SetDock(detail,Dock.Right);summary.Children.Add(detail);summary.Children.Add(count);
            DockPanel.SetDock(summary,Dock.Top);body.Children.Add(summary);
            var scroll=new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            var frame=new Border{CornerRadius=new CornerRadius(9),Padding=new Thickness(6),Child=scroll};
            frame.SetResourceReference(Border.BackgroundProperty,"Surface");
            hint.Margin=new Thickness(0,13,0,0);hint.MinHeight=22;
            DockPanel.SetDock(hint,Dock.Bottom);body.Children.Add(hint);
            body.Children.Add(frame);sheet.Body.Children.Add(body);
            save=UI.ActionButton("导出图片","Save","Outline",()=>Run(ActionKind.Export));
            DockPanel.SetDock(save,Dock.Left);sheet.Footer.Children.Add(save);
            join=sheet.Add("拼成长图复制","Stack","Base",()=>Run(ActionKind.Join));
            copy=sheet.Add("复制图片","Copy","Outline",()=>Run(ActionKind.Copy));
            send=sheet.Add("Windows 分享","Share","Primary",()=>Run(ActionKind.Share));
            sheet.Win.Closed+=delegate{if(windows!=null)windows.Dispose();};
            Rebuild();
        }
        public void Open(){sheet.Win.ShowDialog();}
        void Hint()
        {
            int originals=queue.Count(c=>c.Original && c.Shot.Edited);
            hint.SetResourceReference(TextBlock.ForegroundProperty,originals==0?"Quiet":"DangerInk");
            hint.Text=originals==0?"分享时由你选择应用和收件人。也可以复制后粘贴到聊天窗口。":
                originals+" 张图片将使用未遮挡、未裁剪的原图，请仔细确认。";
        }
        BitmapSource Preview(Choice c)
        {
            if(!c.Original)return c.Shot.Thumb;
            BitmapSource image;
            if(!originalThumbs.TryGetValue(c.Shot,out image))
            {
                using(var src=Pixels.Load(c.Shot.Original))
                using(var small=Pixels.Thumb(src,240,140)) image=Pixels.Source(small);
                originalThumbs[c.Shot]=image;
            }
            return image;
        }
        Button RowButton(string icon,string label,Action action)
        {
            var b=UI.ActionButton(null,icon,"Square",action);
            b.ToolTip=label;AutomationProperties.SetName(b,label);
            b.Margin=new Thickness(3,0,0,0);return b;
        }
        void Rebuild()
        {
            rows.Children.Clear();
            count.Text="已勾选 "+queue.Count+" 张";
            join.Visibility=queue.Count>1?Visibility.Visible:Visibility.Collapsed;
            UI.SetIcon(copy,"Copy",queue.Count>1?"复制 "+queue.Count+" 张":"复制图片",
                queue.Count>1?"复制多个 PNG 文件，可在支持附件的聊天应用里粘贴":"复制当前效果",17);
            Hint();
            for(int i=0;i<queue.Count;i++)
            {
                int index=i;
                var c=queue[index];
                var row=new DockPanel{Height=64};
                var border=new Border{Padding=new Thickness(8),Margin=new Thickness(1,2,1,3),CornerRadius=new CornerRadius(6),Child=row};
                border.SetResourceReference(Border.BackgroundProperty,"Card");
                var sequence=UI.Label((index+1).ToString("D2"),13,true,"Quiet");
                sequence.Width=32;sequence.TextAlignment=TextAlignment.Center;row.Children.Add(sequence);
                var pic=new Image{Source=Preview(c),Width=102,Height=60,Stretch=Stretch.Uniform};
                RenderOptions.SetBitmapScalingMode(pic,BitmapScalingMode.HighQuality);
                row.Children.Add(pic);
                var buttons=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
                if(c.Shot.Edited)
                {
                    var version=UI.ActionButton(c.Version,"Down","Base",()=>{
                        new Menu().Item("编辑版",c.Original?null:"Check",()=>Switch(index,false))
                            .Item("原图（无标注）",c.Original?"Check":null,()=>Switch(index,true))
                            .Show((FrameworkElement)buttons.Children[0]);
                    });
                    version.Margin=new Thickness(0,0,8,0);
                    version.SetResourceReference(Control.ForegroundProperty,c.Original?"DangerInk":"Green");
                    if(!c.Original)version.SetResourceReference(Control.BackgroundProperty,"Pale");
                    buttons.Children.Add(version);
                }
                else
                {
                    var unchanged=UI.Label("原图",13,false,"Quiet");
                    unchanged.Margin=new Thickness(0,0,29,0);buttons.Children.Add(unchanged);
                }
                var up=RowButton("Up","上移",()=>Move(index,-1));up.IsEnabled=index>0;
                var down=RowButton("Down","下移",()=>Move(index,1));down.IsEnabled=index<queue.Count-1;
                buttons.Children.Add(up);buttons.Children.Add(down);
                buttons.Children.Add(new Border{Style=UI.Style("RuleV"),Height=16});
                buttons.Children.Add(RowButton("Close","从发送列表移除",()=>{
                    queue.RemoveAt(index);remove(c.Shot);
                    if(queue.Count==0)sheet.Win.Close();else Rebuild();
                }));
                DockPanel.SetDock(buttons,Dock.Right);row.Children.Add(buttons);
                var info=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(13,0,3,0)};
                var name=UI.Label(c.Shot.Title==c.Shot.TimeLabel?c.Shot.DateLabel+"  "+c.Shot.TimeLabel:c.Shot.Title,14,true,"Ink");
                name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;name.ToolTip=c.Shot.Description;
                info.Children.Add(name);
                var dims=UI.Label(c.Original?"未裁剪 · 未遮挡":c.Shot.Detail+" px",12,false,"Quiet");
                dims.Margin=new Thickness(0,4,0,0);info.Children.Add(dims);row.Children.Add(info);
                rows.Children.Add(border);
            }
        }
        internal void Move(int i,int delta)
        {
            int to=i+delta;
            if(to<0 || to>=queue.Count)return;
            var temp=queue[i];queue[i]=queue[to];queue[to]=temp;
            Rebuild(); ((FrameworkElement)rows.Children[to]).BringIntoView();
        }
        void Switch(int index,bool source)
        {
            var previous=queue[index];
            if(previous.Original==source)return;
            if(source && !UI.Confirm(sheet.Win,"原图会显示所有已遮挡和裁掉的内容。确定在本次发送中使用原图？")) return;
            try
            {
                var next=new Choice(previous.Shot,source);Preview(next);
                queue[index]=next;Rebuild();
            }
            catch(Exception ex){UI.Error(sheet.Win,ex);}
        }
        async void Run(ActionKind action)
        {
            if(sheet.Working || queue.Count==0)return;
            string destination=null;
            if(action==ActionKind.Export)
            {
                using(var picker=new Forms.FolderBrowserDialog{Description="选择保存这些 PNG 图片的文件夹",ShowNewFolderButton=true})
                {
                    if(picker.ShowDialog(new OwnerHandle(sheet.Win))!=Forms.DialogResult.OK)return;
                    destination=picker.SelectedPath;
                }
            }
            var choices=queue.ToArray();
            sheet.Lock(true);save.IsEnabled=false;
            hint.Text="正在生成 "+choices.Length+" 张图片…";
            bool close=false;
            try
            {
                var files=await Task.Run(()=>outgoing.Prepare(choices));
                switch(action)
                {
                    case ActionKind.Copy:
                        Pasteboard.CopyFiles(files);
                        Result=files.Length>1?"已复制 "+files.Length+" 个 PNG 文件，可粘贴发送":"已复制图片，可粘贴发送";
                        close=true;break;
                    case ActionKind.Join:
                        using(var joined=await Task.Run(()=>Outbox.Join(files))) Pasteboard.CopyImage(joined);
                        Result="已拼成长图并复制，可粘贴发送";close=true;break;
                    case ActionKind.Export:
                        await Task.Run(()=>Outbox.Export(files,destination));
                        Result="已导出 "+files.Length+" 张图片";close=true;break;
                    case ActionKind.Share:
                        if(windows==null)windows=new WindowsShare(new WindowInteropHelper(sheet.Win).Handle);
                        await windows.ShowAsync(files);
                        Hint();break;
                }
            }
            catch(Exception ex)
            {
                Hint();
                if(action==ActionKind.Share)
                    UI.Error(sheet.Win,new IOException("暂时无法打开 Windows 分享。可以复制图片或导出后发送。\n\n"+ex.Message));
                else UI.Error(sheet.Win,ex);
            }
            finally{sheet.Lock(false);save.IsEnabled=true;}
            if(close){Successful=true;sheet.Win.Close();}
        }
    }
    internal sealed class OwnerHandle:Forms.IWin32Window
    {
        readonly IntPtr handle;
        public OwnerHandle(Window window){handle=new WindowInteropHelper(window).Handle;}
        public IntPtr Handle {get{return handle;}}
    }
}
