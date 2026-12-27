using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ShiPing
{
    internal sealed class Shortcut
    {
        internal static readonly Shortcut Default=new Shortcut(4,'Q');
        internal static readonly Shortcut RecordDefault=new Shortcut(4,'W');
        internal static readonly Shortcut Off=new Shortcut(0,0);
        public readonly uint Modifiers;
        public readonly uint Key;
        internal Shortcut(uint modifiers,uint key){Modifiers=modifiers;Key=key;}
        public bool Same(Shortcut other){return other!=null && other.Key==Key && other.Modifiers==Modifiers;}
        public bool Valid
        {
            get
            {
                if(Modifiers>7)return false;
                if(Key==0)return Modifiers==0;
                // F12 belongs to the Windows debugger. Bare typing keys must not be swallowed.
                if(Key==0x7B)return false;
                if((Key>=0x70 && Key<=0x87) || Key==0x2C) return true;
                if(Modifiers==0)return false;
                return (Key>='A' && Key<='Z') || (Key>='0' && Key<='9') ||
                    (Key>=0x60 && Key<=0x6F) || (Key>=0x20 && Key<=0x28) ||
                    (Key>=0xBA && Key<=0xC0) || (Key>=0xDB && Key<=0xDE) || Key==0x2D;
            }
        }
        public static string ModText(uint flags)
        {
            var parts=new List<string>();
            if((flags&2)!=0)parts.Add("Ctrl");
            if((flags&1)!=0)parts.Add("Alt");
            if((flags&4)!=0)parts.Add("Shift");
            return String.Join(" + ",parts);
        }
        public string Text
        {
            get
            {
                if(Key==0)return "已停用";
                string main;
                if(Key>='0' && Key<='9')main=((char)Key).ToString();
                else if(Key==0x2C)main="Print Screen";
                else if(Key>=0x60 && Key<=0x69)main="Num "+(Key-0x60);
                else if(Key>=0xBA && Key<=0xC0)main=";=,-./`"[(int)Key-0xBA].ToString();
                else if(Key>=0xDB && Key<=0xDE)main=new[]{"[","\\","]","'"}[(int)Key-0xDB];
                else main=KeyInterop.KeyFromVirtualKey((int)Key).ToString();
                return Modifiers==0?main:ModText(Modifiers)+" + "+main;
            }
        }
    }

    internal sealed class KeyRecorder
    {
        static KeyRecorder current;
        readonly Sheet dialog;
        readonly Func<Shortcut,bool> apply;
        readonly TextBlock display=UI.Label("",22,true,"Green");
        readonly TextBlock feedback=UI.Label("",12,false,"Quiet");
        readonly Button accept;
        Shortcut candidate;
        internal Window Window {get{return dialog.Win;}}
        public KeyRecorder(Window parent,Shortcut initial,Func<Shortcut,bool> update,bool movie=false)
        {
            apply=update;
            dialog=new Sheet(parent,movie?"录屏快捷键":"截图快捷键","Keyboard",474,302);
            var stack=new StackPanel();
            var note=UI.Label("直接按下新的组合键，也可以单独使用功能键。",14,false,"Ink");
            note.Margin=new Thickness(0,1,0,13);stack.Children.Add(note);
            var keycap=new Border{CornerRadius=new CornerRadius(9),Height=70,Child=display,BorderThickness=new Thickness(1)};
            keycap.SetResourceReference(Border.BackgroundProperty,"Surface");
            keycap.SetResourceReference(Border.BorderBrushProperty,"FocusLine");
            display.TextAlignment=TextAlignment.Center;
            display.HorizontalAlignment=HorizontalAlignment.Center;
            stack.Children.Add(keycap);
            feedback.Margin=new Thickness(0,10,0,0);
            stack.Children.Add(feedback);dialog.Body.Children.Add(stack);
            var reset=UI.ActionButton("恢复默认",null,"Base",()=>Set(movie?Shortcut.RecordDefault:Shortcut.Default));
            var off=UI.ActionButton("停用",null,"Base",()=>Set(Shortcut.Off));
            DockPanel.SetDock(reset,Dock.Left);DockPanel.SetDock(off,Dock.Left);
            dialog.Footer.Children.Add(reset);dialog.Footer.Children.Add(off);
            dialog.Add("取消",null,"Outline",()=>dialog.Win.Close());
            accept=dialog.Add("保存",null,"Primary",Save);
            dialog.Win.PreviewKeyDown+=KeyDown;
            dialog.Win.PreviewKeyUp+=KeyUp;
            Set(initial);
        }
        public void Open()
        {
            current=this;
            try{dialog.Win.ShowDialog();}
            finally{current=null;}
        }
        public static bool AcceptRegisteredKey(Shortcut key)
        {
            if(current==null || !current.dialog.Win.IsActive || key==null)return false;
            current.Set(key);return true;
        }
        void Set(Shortcut value)
        {
            candidate=value;accept.IsEnabled=true;display.Text=value.Text;
            feedback.SetResourceReference(TextBlock.ForegroundProperty,"Quiet");
            feedback.Text=value.Key==0?"停用后仍可使用主窗口按钮或托盘菜单。":
                "支持 Ctrl、Alt、Shift 组合。按 Esc 取消，按回车保存。";
        }
        void Error(string message)
        {
            feedback.SetResourceReference(TextBlock.ForegroundProperty,"DangerInk");
            feedback.Text=message;accept.IsEnabled=false;
        }
        static bool IsModifier(Key key)
        {
            return key==Key.LeftCtrl || key==Key.RightCtrl || key==Key.LeftAlt || key==Key.RightAlt ||
                key==Key.LeftShift || key==Key.RightShift || key==Key.LWin || key==Key.RWin;
        }
        void KeyDown(object sender,KeyEventArgs e)
        {
            Key key=e.Key==Key.System?e.SystemKey:e.Key==Key.ImeProcessed?e.ImeProcessedKey:e.Key;
            if(key==Key.Escape || key==Key.Tab || e.IsRepeat)return;
            if(key==Key.F4 && Keyboard.Modifiers==ModifierKeys.Alt)return;
            if(key==Key.Return && Keyboard.Modifiers==ModifierKeys.None)
            {
                e.Handled=true;
                if(accept.IsEnabled)Save();
                return;
            }
            e.Handled=true;
            uint mods=(uint)Keyboard.Modifiers;
            if((mods&8)!=0){Error("请使用 Ctrl、Alt 或 Shift，不要使用 Windows 键。");return;}
            if(IsModifier(key))
            {
                display.Text=Shortcut.ModText(mods)+" + …";return;
            }
            var choice=new Shortcut(mods,(uint)KeyInterop.VirtualKeyFromKey(key));
            if(choice.Key==0 || !choice.Valid)
            {
                display.Text="请重新按键";
                Error(choice.Key==0x7B?"F12 由系统保留，请选择其他键。":"请按组合键，例如 Ctrl + Alt + S，或单独按 F1 到 F11。");
                return;
            }
            Set(choice);
        }
        void KeyUp(object sender,KeyEventArgs e)
        {
            if(display.Text.EndsWith("…") && Keyboard.Modifiers==ModifierKeys.None) display.Text=candidate.Text;
        }
        void Save()
        {
            try
            {
                if(!apply(candidate)){Error("该快捷键不可用或已被占用。已保留原设置，请换一组。");return;}
                dialog.Win.Close();
            }
            catch(Exception ex){UI.Error(dialog.Win,ex);}
        }
    }
}
