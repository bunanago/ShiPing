using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ShiPing
{
    internal sealed class TrashDialog
    {
        readonly Sheet sheet;
        readonly HistoryStore store;
        readonly Action<Shot> onRestored;
        readonly Action<string> onDeleted;
        readonly Action onCleared;
        readonly StackPanel rows=new StackPanel();
        readonly ScrollViewer scroll;
        readonly StackPanel emptyState=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        readonly TextBlock count=UI.Label("",15,true,"Ink");
        readonly Button clearAll;
        List<TrashedShot> entries=new List<TrashedShot>();
        public Window Window {get{return sheet.Win;}}
        internal Func<string,bool> ConfirmClear {get;set;}
        internal IReadOnlyList<TrashedShot> Entries {get{return entries;}}
        public TrashDialog(Window parent,HistoryStore history,Action<Shot> restored,Action<string> deleted,Action cleared)
        {
            store=history;onRestored=restored;onDeleted=deleted;onCleared=cleared;
            sheet=new Sheet(parent,"历史删除","TrashHistory",700,560);
            var body=new DockPanel();
            var summary=new DockPanel{Margin=new Thickness(0,0,0,12)};
            var detail=UI.Label("可恢复图片与编辑记录，彻底删除会从电脑永久清除",12,false,"Quiet");
            DockPanel.SetDock(detail,Dock.Right);summary.Children.Add(detail);summary.Children.Add(count);
            DockPanel.SetDock(summary,Dock.Top);body.Children.Add(summary);
            scroll=new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            var emptyGlyph=new ContentControl{Content=UI.Symbol("TrashHistory",38),HorizontalAlignment=HorizontalAlignment.Center};
            emptyGlyph.SetResourceReference(Control.ForegroundProperty,"Minor");
            var emptyTitle=UI.Label("暂无已删除的截图",14,true,"Quiet");
            emptyTitle.HorizontalAlignment=HorizontalAlignment.Center;emptyTitle.Margin=new Thickness(0,12,0,4);
            var emptyHint=UI.Label("删除的截图会暂存在这里，随时可以恢复或彻底删除",12,false,"Minor");
            emptyHint.HorizontalAlignment=HorizontalAlignment.Center;
            emptyState.Children.Add(emptyGlyph);emptyState.Children.Add(emptyTitle);emptyState.Children.Add(emptyHint);
            var host=new Grid();
            host.Children.Add(scroll);host.Children.Add(emptyState);
            var frame=new Border{CornerRadius=new CornerRadius(9),Padding=new Thickness(6),Child=host};
            frame.SetResourceReference(Border.BackgroundProperty,"Surface");
            body.Children.Add(frame);
            sheet.Body.Children.Add(body);
            clearAll=new Button{Name="ClearAllTrash",Style=UI.Style("Danger")};
            UI.SetIcon(clearAll,"Trash","清空历史删除","永久删除所有已删除的截图",15);
            clearAll.Click+=delegate{ClearAll();};
            DockPanel.SetDock(clearAll,Dock.Left);
            sheet.Footer.Children.Add(clearAll);
            sheet.Add("关闭",null,"Outline",()=>sheet.Win.Close());
            Reload();
        }
        public void Open(){sheet.Win.ShowDialog();}
        public void Reload()
        {
            try{entries=store.TrashEntries();}
            catch(Exception ex){entries=new List<TrashedShot>();UI.Error(sheet.Win,ex);}
            Rebuild();
        }
        void Rebuild()
        {
            rows.Children.Clear();
            bool hasItems=entries.Count>0;
            count.Text=hasItems?"已删除 "+entries.Count+" 张":"暂无已删除的截图";
            clearAll.IsEnabled=hasItems;
            emptyState.Visibility=hasItems?Visibility.Collapsed:Visibility.Visible;
            scroll.Visibility=hasItems?Visibility.Visible:Visibility.Collapsed;
            foreach(var item in entries)
            {
                var entry=item;
                var row=new DockPanel{MinHeight=62};
                var card=new Border{Padding=new Thickness(10,8,10,8),Margin=new Thickness(1,2,1,4),
                    CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Child=row,Tag=entry.Id};
                card.SetResourceReference(Border.BackgroundProperty,"Card");
                card.SetResourceReference(Border.BorderBrushProperty,"Rule");
                var thumbBox=new Border{Width=96,Height=58,CornerRadius=new CornerRadius(5),Padding=new Thickness(2),
                    BorderThickness=new Thickness(1),VerticalAlignment=VerticalAlignment.Center};
                thumbBox.SetResourceReference(Border.BackgroundProperty,"Surface");
                thumbBox.SetResourceReference(Border.BorderBrushProperty,"Rule");
                if(entry.Thumb!=null)
                {
                    var pic=new Image{Source=entry.Thumb,Stretch=Stretch.Uniform};
                    RenderOptions.SetBitmapScalingMode(pic,BitmapScalingMode.HighQuality);
                    thumbBox.Child=pic;
                }
                else
                {
                    var placeholder=new ContentControl{Content=UI.Symbol("Photo",22),
                        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
                    placeholder.SetResourceReference(Control.ForegroundProperty,"Minor");
                    thumbBox.Child=placeholder;
                }
                row.Children.Add(thumbBox);

                var buttons=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,
                    Margin=new Thickness(10,0,0,0)};
                var restoreBtn=new Button{Name="RestoreTrashItem",Style=UI.Style("RestoreAction"),
                    Margin=new Thickness(0,0,10,0),Tag=entry.Id};
                UI.SetIcon(restoreBtn,"Undo","恢复","恢复到历史记录并还原 PNG",15);
                AutomationProperties.SetName(restoreBtn,"恢复 "+entry.Title);
                restoreBtn.Click+=delegate{Restore(entry);};
                var deleteBtn=new Button{Name="PermanentDeleteTrashItem",Style=UI.Style("Danger"),Tag=entry.Id};
                UI.SetIcon(deleteBtn,"Trash","彻底删除","从电脑永久删除，无法恢复",15);
                AutomationProperties.SetName(deleteBtn,"彻底删除 "+entry.Title);
                deleteBtn.Click+=delegate{PermanentDelete(entry);};
                buttons.Children.Add(restoreBtn);
                buttons.Children.Add(deleteBtn);
                DockPanel.SetDock(buttons,Dock.Right);
                row.Children.Add(buttons);

                var info=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,4,0)};
                var titleLine=new Grid();
                titleLine.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                titleLine.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                string displayTitle=entry.Broken?"记录不可用":
                    (entry.Title==entry.TimeLabel?entry.DateLabel+"  "+entry.TimeLabel:entry.Title);
                var title=UI.Label(displayTitle,14,true,"Ink");
                title.TextWrapping=TextWrapping.NoWrap;
                title.TextTrimming=TextTrimming.CharacterEllipsis;
                title.MaxWidth=210;
                title.ToolTip=entry.Description;
                titleLine.Children.Add(title);
                if(entry.Edited)
                {
                    var badgeText=UI.Label("已编辑",11,false,"Green");
                    badgeText.TextWrapping=TextWrapping.NoWrap;
                    var badge=new Border{CornerRadius=new CornerRadius(4),Padding=new Thickness(6,1,6,1),
                        Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center,
                        BorderThickness=new Thickness(0.75),Child=badgeText};
                    badge.SetResourceReference(Border.BackgroundProperty,"Pale");
                    badge.SetResourceReference(Border.BorderBrushProperty,"FocusLine");
                    Grid.SetColumn(badge,1);
                    titleLine.Children.Add(badge);
                }
                else if(entry.Broken)
                {
                    var brokenText=UI.Label("文件缺失",11,false,"DangerInk");
                    brokenText.Margin=new Thickness(8,0,0,0);
                    brokenText.TextWrapping=TextWrapping.NoWrap;
                    Grid.SetColumn(brokenText,1);
                    titleLine.Children.Add(brokenText);
                }
                info.Children.Add(titleLine);

                string metaText=entry.Broken
                    ?"删除于 "+entry.DeletedLabel+"  ·  原图或编辑记录缺失"
                    :"删除于 "+entry.DeletedLabel+"  ·  截图 "+entry.CapturedLabel+(entry.Width>0 && entry.Height>0?"  ·  "+entry.Detail:"");
                var meta=UI.Label(metaText,12,false,"Quiet");
                meta.Margin=new Thickness(0,5,0,0);
                meta.TextWrapping=TextWrapping.NoWrap;
                meta.TextTrimming=TextTrimming.CharacterEllipsis;
                meta.ToolTip=metaText;
                info.Children.Add(meta);
                row.Children.Add(info);
                rows.Children.Add(card);
            }
        }
        void Restore(TrashedShot entry)
        {
            if(entry==null || sheet.Working)return;
            try
            {
                var restored=store.RestoreFromTrash(entry.Id);
                entries.RemoveAll(x=>String.Equals(x.Id,entry.Id,StringComparison.OrdinalIgnoreCase));
                Rebuild();
                if(onRestored!=null && restored!=null)onRestored(restored);
            }
            catch(Exception ex)
            {
                Reload();
                UI.Error(sheet.Win,ex);
            }
        }
        void PermanentDelete(TrashedShot entry)
        {
            if(entry==null || sheet.Working)return;
            try
            {
                store.PermanentDeleteFromTrash(entry.Id);
                entries.RemoveAll(x=>String.Equals(x.Id,entry.Id,StringComparison.OrdinalIgnoreCase));
                Rebuild();
                if(onDeleted!=null)onDeleted(entry.Id);
            }
            catch(Exception ex)
            {
                Reload();
                UI.Error(sheet.Win,ex);
            }
        }
        internal void ClearAll()
        {
            if(entries.Count==0 || sheet.Working)return;
            string prompt="确定彻底清空历史删除中的 "+entries.Count+" 张截图？\n所有文件将从电脑永久删除，无法恢复。";
            bool ok=ConfirmClear!=null?ConfirmClear(prompt):UI.Confirm(sheet.Win,prompt);
            if(!ok)return;
            try
            {
                store.ClearTrash();
                entries.Clear();
                Rebuild();
                if(onCleared!=null)onCleared();
            }
            catch(Exception ex)
            {
                Reload();
                UI.Error(sheet.Win,ex);
            }
        }
    }
}
