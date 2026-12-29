using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace WindowsBoost
{
    // Uma mudança reversível no sistema. Capture() descreve o estado atual e Restore() volta a ele.
    abstract class Op
    {
        public abstract string Key { get; }
        public virtual bool Exists() { return true; }
        public abstract bool IsActive();
        public abstract string Capture();
        public abstract void Apply();
        // saved == null: não há backup, então volta ao padrão do Windows.
        public abstract void Restore(string saved);
    }

    class RegOp : Op
    {
        readonly RegistryHive hive; readonly string path, name; readonly object value, def;

        public RegOp(string root, string path, string name, object value, object def)
        {
            hive = root == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
            this.path = path; this.name = name; this.value = value; this.def = def;
        }

        public override string Key { get { return "reg|" + hive + "|" + path + "|" + name; } }

        RegistryKey Base() { return RegistryKey.OpenBaseKey(hive, RegistryView.Registry64); }

        public override bool IsActive()
        {
            using (var b = Base()) using (var k = b.OpenSubKey(path))
                return k != null && Encode(k.GetValue(name)) == Encode(value);
        }

        static string Encode(object v)
        {
            if (v == null) return "absent";
            if (v is int) return "dword:" + ((int)v).ToString(CultureInfo.InvariantCulture);
            if (v is byte[]) return "binary:" + BitConverter.ToString((byte[])v);
            if (v is string) return "string:" + v;
            throw new Exception("Tipo de valor inesperado no registro; nada foi alterado.");
        }

        static object Decode(string s)
        {
            int i = s.IndexOf(':');
            string kind = i < 0 ? s : s.Substring(0, i), body = i < 0 ? "" : s.Substring(i + 1);
            if (kind == "dword") return int.Parse(body, CultureInfo.InvariantCulture);
            if (kind == "binary") return body == "" ? new byte[0] : body.Split('-').Select(x => Convert.ToByte(x, 16)).ToArray();
            if (kind == "string") return body;
            return null;
        }

        public override string Capture()
        {
            using (var b = Base()) using (var k = b.OpenSubKey(path))
                return k == null ? "nokey" : Encode(k.GetValue(name));
        }

        public override void Apply() { Write(value); }

        void Write(object v)
        {
            var kind = v is int ? RegistryValueKind.DWord : v is byte[] ? RegistryValueKind.Binary : RegistryValueKind.String;
            using (var b = Base()) using (var k = b.CreateSubKey(path)) k.SetValue(name, v, kind);
        }

        public override void Restore(string saved)
        {
            object v = saved == null ? def : Decode(saved);
            if (v != null) { Write(v); return; }
            using (var b = Base())
            {
                using (var k = b.OpenSubKey(path, true)) if (k != null) k.DeleteValue(name, false);
                if (saved != "nokey") return;
                // A chave não existia antes: remove as que ficaram vazias.
                DropIfEmpty(b, path);
                if (path.EndsWith("\\PerfOptions")) DropIfEmpty(b, path.Substring(0, path.LastIndexOf('\\')));
            }
        }

        static void DropIfEmpty(RegistryKey b, string p)
        {
            bool empty;
            using (var k = b.OpenSubKey(p)) empty = k != null && k.ValueCount == 0 && k.SubKeyCount == 0;
            if (empty) b.DeleteSubKey(p, false);
        }
    }

    class ServiceOp : Op
    {
        readonly string svc, def;
        public ServiceOp(string svc, string def) { this.svc = svc; this.def = def; }
        public override string Key { get { return "svc|" + svc; } }

        object Get(string value)
        {
            using (var k = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services\\" + svc))
                return k == null ? null : k.GetValue(value);
        }

        public override bool Exists() { return Get("Start") is int; }
        public override bool IsActive() { return Equals(Get("Start"), 4); }

        public static bool Running(string svc) { return Regex.IsMatch(Sys.Run("sc.exe", "query \"" + svc + "\"").Output, @":\s*4\s"); }

        public override string Capture()
        {
            int start = (int)Get("Start");
            string mode = start == 4 ? "disabled" : start == 3 ? "demand" : Equals(Get("DelayedAutostart"), 1) ? "delayed-auto" : "auto";
            return mode + (Running(svc) ? ";running" : "");
        }

        public override void Apply()
        {
            Sys.Check("sc.exe", "config \"" + svc + "\" start= disabled");
            Sys.Run("sc.exe", "stop \"" + svc + "\"");
        }

        public override void Restore(string saved)
        {
            string[] p = (saved ?? def).Split(';');
            Sys.Check("sc.exe", "config \"" + svc + "\" start= " + p[0]);
            if (p.Length > 1) Sys.Run("sc.exe", "start \"" + svc + "\"");
        }
    }

    class TaskOp : Op
    {
        readonly string task;
        public TaskOp(string task) { this.task = task; }
        public override string Key { get { return "task|" + task; } }
        public override bool Exists() { return File.Exists(Path.Combine(Environment.SystemDirectory, "Tasks", task)) || Query().Code == 0; }
        RunResult Query() { return Sys.Run("schtasks.exe", "/Query /XML /TN \"" + task + "\""); }
        public override bool IsActive() { return Regex.IsMatch(Query().Output, @"<Settings>[\s\S]*<Enabled>false</Enabled>"); }
        public override string Capture() { return IsActive() ? "off" : "on"; }
        public override void Apply() { Sys.Check("schtasks.exe", "/Change /TN \"" + task + "\" /Disable"); }
        public override void Restore(string saved) { if (saved != "off") Sys.Check("schtasks.exe", "/Change /TN \"" + task + "\" /Enable"); }
    }

    class PowerPlanOp : Op
    {
        const string High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61", Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public override string Key { get { return "powerplan"; } }
        public override string Capture()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes"))
                return (k == null ? "" : k.GetValue("ActivePowerScheme") as string ?? "").ToLowerInvariant();
        }
        public override bool IsActive() { string g = Capture(); return g == High || g == Ultimate; }
        public override void Apply() { Sys.Check("powercfg.exe", "/setactive " + High); }
        public override void Restore(string saved)
        {
            Guid g;
            Sys.Check("powercfg.exe", "/setactive " + (Guid.TryParse(saved, out g) ? g.ToString() : Balanced));
        }
    }

    class HibernateOp : Op
    {
        public override string Key { get { return "hibernate"; } }
        public override bool IsActive()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power"))
                return k != null && Equals(k.GetValue("HibernateEnabled"), 0);
        }
        public override string Capture() { return IsActive() ? "off" : "on"; }
        public override void Apply() { Sys.Check("powercfg.exe", "/hibernate off"); }
        public override void Restore(string saved) { Sys.Check("powercfg.exe", "/hibernate " + (saved == "off" ? "off" : "on")); }
    }

    // Opção de inicialização (bcdedit). Só administradores conseguem ler; sem isso, aparece como desligado.
    class BcdOp : Op
    {
        readonly string name, value;
        public BcdOp(string name, string value) { this.name = name; this.value = value; }
        public override string Key { get { return "bcd|" + name; } }

        public override string Capture()
        {
            var r = Sys.Run("bcdedit.exe", "/enum {current}");
            if (r.Code != 0) throw new Exception(r.Output);
            var m = Regex.Match(r.Output, name + @"\s+(\w+)", RegexOptions.IgnoreCase);
            if (!m.Success) return "absent";
            string v = m.Groups[1].Value.ToLowerInvariant();
            return v == "sim" ? "yes" : v.StartsWith("n") ? "no" : v;
        }
        public override bool IsActive() { return Sys.IsAdmin && Capture() == value; }
        public override void Apply() { Sys.Check("bcdedit.exe", "/set " + name + " " + value); }
        public override void Restore(string saved)
        {
            if (saved == null || saved == "absent") Sys.Check("bcdedit.exe", "/deletevalue " + name);
            else Sys.Check("bcdedit.exe", "/set " + name + " " + saved);
        }
    }

    class Tweak
    {
        public string Id, Title, Text, Warn;
        public bool Recommended, Reboot, Broken;
        public List<Op> Ops = new List<Op>();

        IEnumerable<Op> Live { get { return Ops.Where(o => o.Exists()); } }
        public bool Available { get { return Live.Any(); } }
        public bool IsActive() { var l = Live.ToList(); return l.Count > 0 && l.All(o => o.IsActive()); }

        public void Apply(Backup backup)
        {
            var done = new List<Op>();
            try
            {
                foreach (var op in Live.ToList())
                {
                    if (op.IsActive()) continue;
                    backup.Keep(op.Key, op.Capture());
                    done.Add(op);
                    op.Apply();
                }
            }
            catch
            {
                // Falhou no meio: desfaz o que já tinha mudado para não deixar o ajuste pela metade.
                foreach (var op in done)
                {
                    try { op.Restore(backup.Get(op.Key)); backup.Forget(op.Key); }
                    catch (Exception e) { Sys.Log("Falha ao desfazer " + op.Key + ": " + e.Message); }
                }
                throw;
            }
        }

        public void Revert(Backup backup)
        {
            foreach (var op in Live.ToList())
            {
                string saved = backup.Get(op.Key);
                if (saved == null && !op.IsActive()) continue;
                op.Restore(saved);
                backup.Forget(op.Key);
            }
        }

        public bool HasBackup(Backup b) { return Ops.Any(o => b.Get(o.Key) != null); }
    }

    // Valores originais, gravados em disco antes de cada mudança.
    class Backup
    {
        readonly string file; readonly Dictionary<string, string> data;
        static JavaScriptSerializer Json { get { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; } }

        public Backup(string file)
        {
            this.file = file;
            data = File.Exists(file) ? Json.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) : new Dictionary<string, string>();
        }
        public string Get(string key) { string v; return data.TryGetValue(key, out v) ? v : null; }
        public void Keep(string key, string value) { if (!data.ContainsKey(key)) { data[key] = value; Save(); } }
        public void Forget(string key) { if (data.Remove(key)) Save(); }
        void Save()
        {
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(data));
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }
    }

    class CleanTarget
    {
        public string Title, Text;
        public bool Default, IsBin, IsUpdate;
        public int MinHours;
        public string[] Dirs = new string[0];

        public long Measure() { return IsBin ? Sys.BinSize() : Dirs.Sum(d => Walk(d, false)); }

        public long Clean()
        {
            if (IsBin) { long b = Sys.BinSize(); Sys.EmptyBin(); return b - Sys.BinSize(); }
            if (!IsUpdate) return Dirs.Sum(d => Walk(d, true));
            bool running = ServiceOp.Running("wuauserv");
            if (running) Sys.Run("net.exe", "stop wuauserv /y");
            try { return Dirs.Sum(d => Walk(d, true)); }
            finally { if (running) Sys.Run("net.exe", "start wuauserv"); }
        }

        // Nunca segue atalhos de pasta (junctions) e pula o que está em uso ou é recente demais.
        long Walk(string dir, bool delete)
        {
            long sum = 0;
            var d = new DirectoryInfo(dir);
            FileSystemInfo[] items;
            try { if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0) return 0; items = d.GetFileSystemInfos(); }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
            foreach (var i in items)
            {
                try
                {
                    if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    bool old = MinHours == 0 || (i.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-MinHours) && i.CreationTimeUtc < DateTime.UtcNow.AddHours(-MinHours));
                    var f = i as FileInfo;
                    if (f == null)
                    {
                        sum += Walk(i.FullName, delete);
                        if (delete && old && !Directory.EnumerateFileSystemEntries(i.FullName).Any()) Directory.Delete(i.FullName);
                        continue;
                    }
                    if (!old) continue;
                    long len = f.Length;
                    if (delete) { f.Attributes = FileAttributes.Normal; f.Delete(); }
                    sum += len;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return sum;
        }
    }
}
