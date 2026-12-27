using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using D=System.Drawing;

namespace ShiPing
{
    internal sealed class Sheet
    {
        public readonly Window Win;
        public readonly Grid Body=new Grid();
        public readonly StackPanel Actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        public readonly Button CloseButton=new Button{Style=UI.Style("TitleButton")};
        public readonly DockPanel Footer=new DockPanel{LastChildFill=false};
        public bool Working;
        public Sheet(Window parent,string title,string symbol,int width,int height)
        {
            var screen=SystemParameters.WorkArea;
            Win=new Window{Title=title+" · 拾屏",Owner=parent,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(width,screen.Width-20),Height=Math.Min(height,screen.Height-20),ResizeMode=ResizeMode.NoResize,
                FontFamily=UI.Font,FontSize=14,UseLayoutRounding=true};
            Win.SetResourceReference(Window.BackgroundProperty,"Panel");Win.SetResourceReference(Window.ForegroundProperty,"Ink");
            var holder=new Border{BorderThickness=new Thickness(1)};
            holder.SetResourceReference(Border.BorderBrushProperty,"Border");
            holder.SetResourceReference(Border.BackgroundProperty,"Panel");
            var panel=new DockPanel();holder.Child=panel;Win.Content=holder;
            var caption=new DockPanel{Height=55,LastChildFill=true,Margin=new Thickness(20,0,6,0)};
            var text=UI.Caption(symbol,title,20);
            text.Children[0].SetValue(System.Windows.Documents.TextElement.ForegroundProperty,UI.Brush("Green"));
            TextBlock label=(TextBlock)text.Children[1];label.FontWeight=FontWeights.SemiBold;label.FontSize=17;
            label.Margin=new Thickness(10,0,0,1);
            UI.SetIcon(CloseButton,"Close",null,"关闭",17);
            CloseButton.Click+=delegate{if(!Working)Win.Close();};
            DockPanel.SetDock(CloseButton,Dock.Right);caption.Children.Add(CloseButton);caption.Children.Add(text);
            var top=new Border{Child=caption,BorderThickness=new Thickness(0,0,0,1)};
            top.SetResourceReference(Border.BorderBrushProperty,"Rule");DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
            var footer=new Border{Padding=new Thickness(21,13,21,14),BorderThickness=new Thickness(0,1,0,0),Child=Footer};
            footer.SetResourceReference(Border.BorderBrushProperty,"Rule");footer.SetResourceReference(Border.BackgroundProperty,"Side");
            DockPanel.SetDock(Actions,Dock.Right);Footer.Children.Add(Actions);
            DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
            Body.Margin=new Thickness(21,16,21,16);panel.Children.Add(Body);
            UI.Title(Win,CloseButton,54);
            Win.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape&&!Working){e.Handled=true;Win.Close();}};
            Win.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){if(Working)e.Cancel=true;};
        }
        public Button Add(string name,string icon,string style,Action click)
        {
            var b=UI.ActionButton(name,icon,style,click);b.Margin=new Thickness(8,0,0,0);Actions.Children.Add(b);return b;
        }
        public void Lock(bool value)
        {
            Working=value;Actions.IsEnabled=!value;Body.IsEnabled=!value;CloseButton.IsEnabled=!value;
            Win.Cursor=value?Cursors.Wait:Cursors.Arrow;
        }
        public static void OpenPath(string path)
        {
            Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
        }
    }

    internal sealed class Recognition
    {
        readonly Sheet sheet;
        readonly D.Bitmap source;
        readonly Preferences settings;
        readonly Button language=new Button{Style=UI.Style("Outline"),MinHeight=30,Padding=new Thickness(9,4,9,4)};
        readonly TextBox text=new TextBox{AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            FontSize=16,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(12,10,12,10),SpellCheck={IsEnabled=false}};
        readonly TextBlock message=UI.Label("正在本机识别…",12,false,"Quiet");
        readonly Button copy;
        readonly Action<string> copyText;
        List<ReadLanguage> installed;
        string tag;
        int generation;
        public bool Copied;
        public bool Retry {get;private set;}
        internal Window Window {get{return sheet.Win;}}
        internal string Result {get{return text.Text;}}
        public Recognition(Window parent,Preferences settings,D.Bitmap image,bool fromCapture=false,Action<string> copyText=null)
        {
            source=image;this.settings=settings;
            this.copyText=copyText??Pasteboard.CopyText;
            sheet=new Sheet(parent,fromCapture?"划词截图 · 提取文字":"提取文字","Ocr",590,529);
            var layout=new DockPanel();
            var preview=new Image{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.Both,
                MaxWidth=image.Width*2.5,MaxHeight=image.Height*2.5};
            RenderOptions.SetBitmapScalingMode(preview,BitmapScalingMode.HighQuality);
            using(var mini=Pixels.Thumb(image,1070,238)) preview.Source=Pixels.Source(mini);
            var frame=new Border{Height=133,Padding=new Thickness(9),CornerRadius=new CornerRadius(7),Child=preview};
            frame.SetResourceReference(Border.BackgroundProperty,"Mat");
            DockPanel.SetDock(frame,Dock.Top);layout.Children.Add(frame);
            var line=new DockPanel{Margin=new Thickness(0,13,0,10)};
            var head=UI.Label("识别结果",14,true,"Ink");
            DockPanel.SetDock(language,Dock.Right);line.Children.Add(language);line.Children.Add(head);
            DockPanel.SetDock(line,Dock.Top);layout.Children.Add(line);
            message.Margin=new Thickness(0,8,0,0);DockPanel.SetDock(message,Dock.Bottom);layout.Children.Add(message);
            text.SetResourceReference(Control.BackgroundProperty,"Surface");
            System.Windows.Automation.AutomationProperties.SetName(text,"可编辑的识别结果");
            layout.Children.Add(text);sheet.Body.Children.Add(layout);
            sheet.Add(fromCapture?"再划一次":"重新框选",null,"Outline",()=>{Retry=true;sheet.Win.Close();});
            copy=sheet.Add("复制文字","Copy","Primary",Copy);copy.IsEnabled=false;
            var left=UI.Label(fromCapture?"截图已保存  ·  离线识别":"离线识别",12,false,"Quiet");
            DockPanel.SetDock(left,Dock.Left);sheet.Footer.Children.Add(left);
            text.TextChanged+=delegate{copy.IsEnabled=!String.IsNullOrWhiteSpace(text.Text) && !text.IsReadOnly;};
            text.SelectionChanged+=delegate{UI.SetIcon(copy,"Copy",text.SelectionLength>0?"复制选中":"复制文字",null,17);};
            language.Click+=delegate{
                var choices=new Menu();
                if(installed!=null)
                foreach(var lang in installed)
                {
                    var local=lang;
                    choices.Item(local.Name,local.Tag==tag?"Check":null,async ()=>{
                        if(local.Tag==tag)return;
                        tag=local.Tag;settings.OcrLanguage=tag;
                        try{settings.Save();}catch(Exception ex){UI.Error(sheet.Win,ex);}
                        await Recognize();
                    });
                }
                choices.Item("Windows 语言设置","Settings",()=>{try{Sheet.OpenPath("ms-settings:regionlanguage");}catch(Exception ex){UI.Error(sheet.Win,ex);}});
                choices.Show(language);
            };
            sheet.Win.ContentRendered+=async delegate{if(generation==0)await Recognize();};
            sheet.Win.Closed+=delegate{generation++;};
        }
        public void Open(){sheet.Win.ShowDialog();}
        public void Copy()
        {
            if(!copy.IsEnabled || text.IsReadOnly || Copied)return;
            try
            {
                copyText(text.SelectionLength==0?text.Text:text.SelectedText);
                Copied=true;sheet.Win.Close();
            }
            catch(Exception ex){UI.Error(sheet.Win,ex);}
        }
        internal async Task Recognize()
        {
            int request=++generation;
            text.IsReadOnly=true;text.Clear();copy.IsEnabled=false;
            message.Text="正在本机识别…";
            try
            {
                if(installed==null)
                {
                    installed=LocalOcr.Installed();
                    var selected=installed.FirstOrDefault(l=>l.Tag==settings.OcrLanguage)??installed.FirstOrDefault();
                    tag=selected==null?null:selected.Tag;
                }
                if(String.IsNullOrEmpty(tag))
                {
                    language.Content="添加语言";
                    message.Text="请在 Windows 语言设置中安装中文或其他语言的文字识别组件。";
                    return;
                }
                string selectedTag=tag;
                language.Content=UI.Caption("Down",installed.First(l=>l.Tag==tag).Name,14);
                using(var input=Pixels.Copy(source))
                {
                    string result=await Task.Run(()=>LocalOcr.ReadAsync(input,selectedTag));
                    if(request!=generation)return;
                    text.IsReadOnly=false;text.Text=result;text.CaretIndex=0;
                    message.Text=String.IsNullOrWhiteSpace(result)?"没有识别到文字。试着框紧一些，或切换识别语言。":
                        "可直接修改文字。选中部分文字后，只复制选中的内容。";
                    text.Focus();
                }
            }
            catch(Exception ex)
            {
                if(request!=generation)return;
                text.IsReadOnly=false;
                language.Content="语言设置";
                message.Text="识别失败。请确认已安装文字识别语言，或重新框选。";
                message.ToolTip=ex.Message;
            }
        }
    }
}
