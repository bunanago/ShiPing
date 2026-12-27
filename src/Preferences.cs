using System;
using System.IO;
using System.Reflection;
using System.Xml.Serialization;
using Microsoft.Win32;

namespace ShiPing
{
    public sealed class Preferences
    {
        public bool Night=true;
        public uint KeyModifiers=4;
        public uint KeyCode='Q';
        public uint MovieModifiers=4;
        public uint MovieCode='W';
        public bool RecordSound=true;
        public int FrameRate=30;
        public string SaveFolder="";
        [XmlIgnore] internal bool KeyConflict;
        [XmlIgnore] internal bool MovieConflict;
        [XmlIgnore] internal Shortcut CaptureKey
        {
            get{return new Shortcut(KeyModifiers,KeyCode);}
            set{KeyModifiers=value.Modifiers;KeyCode=value.Key;}
        }
        [XmlIgnore] internal Shortcut RecordKey
        {
            get{return new Shortcut(MovieModifiers,MovieCode);}
            set{MovieModifiers=value.Modifiers;MovieCode=value.Key;}
        }
        [XmlIgnore] internal string DataRoot
        {
            get{return String.IsNullOrWhiteSpace(SaveFolder)?Path.GetDirectoryName(Location):Path.GetFullPath(SaveFolder);}
        }
        public bool Initialized;
        public bool LaunchAtLogin=true;
        public string OcrLanguage="";
        public double Width=1156;
        public double Height=754;
        [XmlIgnore] internal string Location;
        static readonly XmlSerializer xml=new XmlSerializer(typeof(Preferences));
        internal static Preferences Load(string home)
        {
            Directory.CreateDirectory(home);
            string path=Path.Combine(home,"preferences.xml");
            Preferences prefs=null;
            if(File.Exists(path))
            {
                try{using(var input=Files.Reader(path)) prefs=(Preferences)xml.Deserialize(input);}
                catch(InvalidOperationException){}
                catch(System.Xml.XmlException){}
                catch(IOException){}
            }
            if(prefs==null) prefs=new Preferences{Initialized=File.Exists(path)};
            prefs.Location=path;
            if(!Double.IsNaN(prefs.Width)) prefs.Width=Math.Max(840,Math.Min(4096,prefs.Width));else prefs.Width=1156;
            if(!Double.IsNaN(prefs.Height)) prefs.Height=Math.Max(520,Math.Min(2160,prefs.Height));else prefs.Height=754;
            if(!prefs.CaptureKey.Valid) prefs.CaptureKey=Shortcut.Default;
            if(!prefs.RecordKey.Valid)prefs.RecordKey=Shortcut.RecordDefault;
            if(prefs.FrameRate!=60)prefs.FrameRate=30;
            if(!String.IsNullOrEmpty(prefs.SaveFolder))
            {
                try{if(!Path.IsPathRooted(prefs.SaveFolder))prefs.SaveFolder="";else prefs.SaveFolder=Path.GetFullPath(prefs.SaveFolder);}
                catch(Exception){prefs.SaveFolder="";}
            }
            return prefs;
        }
        internal void Save(){Files.Serialize(Location,this,xml);}
        internal void Initialize(bool fromLogin)
        {
            if(!Initialized)
            {
                LoginStart.Set(true);Initialized=true;LaunchAtLogin=true;Save();
            }
            else
            {
                // Never reinstate a startup entry a user or administrator removed outside the app.
                LaunchAtLogin=LoginStart.Registered;
                if(!fromLogin && LaunchAtLogin && !LoginStart.CurrentPath) LoginStart.Set(true);
            }
        }
    }

    internal static class LoginStart
    {
        const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name="ShiPing.Desktop";
        public static string Command {get{return "\""+Assembly.GetEntryAssembly().Location+"\" --background";}}
        static string Value
        {
            get {using(var reg=Registry.CurrentUser.OpenSubKey(Key))return reg==null?null:reg.GetValue(Name) as string;}
        }
        public static bool Registered {get{return !String.IsNullOrEmpty(Value);}}
        public static bool CurrentPath {get{return String.Equals(Value,Command,StringComparison.OrdinalIgnoreCase);}}
        public static void Set(bool enabled)
        {
            if(enabled && Command.Length>259) throw new IOException("程序路径太长，无法加入开机启动。请将拾屏放在层级较浅的文件夹。");
            using(var reg=Registry.CurrentUser.CreateSubKey(Key))
            {
                if(enabled)reg.SetValue(Name,Command,RegistryValueKind.String);
                else reg.DeleteValue(Name,false);
            }
        }
    }
}
