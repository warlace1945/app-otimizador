using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace WindowsBoost
{
    class RunResult { public int Code; public string Output; }

    // Conversa com o Windows: comandos, medidores, memória e lixeira.
    static class Sys
    {
        public static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WindowsBoost");
        public static readonly bool IsAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

        public static RunResult Run(string exe, string args)
        {
            string full = Path.Combine(Environment.SystemDirectory, exe == "powershell.exe" ? @"WindowsPowerShell\v1.0\powershell.exe" : exe);
            var enc = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            var si = new ProcessStartInfo(full, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = enc, StandardErrorEncoding = enc };
            using (var p = Process.Start(si))
            {
                var err = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return new RunResult { Code = p.ExitCode, Output = (o + "\n" + err.Result).Trim() };
            }
        }

        public static string Check(string exe, string args)
        {
            var r = Run(exe, args);
            if (r.Code != 0) throw new Exception(r.Output == "" ? exe + " terminou com o código " + r.Code + "." : r.Output);
            return r.Output;
        }

        public static string PowerShell(string script)
        {
            script = "$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';try{" + script + "}catch{[Console]::Out.Write($_.Exception.Message);exit 1}";
            return Check("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
        }

        public static void Log(string line)
        {
            try { File.AppendAllText(Path.Combine(DataDir, "log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + "\r\n"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        [StructLayout(LayoutKind.Sequential)]
        class MemStatus { public uint Length = 64, Load; public ulong Total, Avail, a, b, c, d, e; }
        [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx([In, Out] MemStatus m);
        [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        static long pi, pk, pu;

        public static double Cpu()
        {
            long i, k, u; GetSystemTimes(out i, out k, out u);
            double total = (k - pk) + (u - pu), idle = i - pi;
            pi = i; pk = k; pu = u;
            return total <= 0 ? 0 : Math.Max(0, Math.Min(1, 1 - idle / total));
        }

        public static void Memory(out double used, out double total)
        {
            var m = new MemStatus(); GlobalMemoryStatusEx(m);
            total = m.Total / 1073741824.0; used = total - m.Avail / 1073741824.0;
        }

        // Faz o mesmo que o EmptyStandbyList.exe do pacote, sem programa externo.
        [DllImport("ntdll")] static extern int NtSetSystemInformation(int cls, ref int info, int len);
        [DllImport("advapi32", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
        [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValue(string sys, string name, out long luid);
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct TokenPriv { public int Count; public long Luid; public int Attr; }
        [DllImport("advapi32", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr t, bool all, ref TokenPriv p, int len, IntPtr prev, IntPtr ret);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);

        public static void FreeMemory()
        {
            IntPtr token;
            if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x28, out token)) throw new System.ComponentModel.Win32Exception();
            try
            {
                foreach (string name in new[] { "SeProfileSingleProcessPrivilege", "SeIncreaseQuotaPrivilege" })
                {
                    var p = new TokenPriv { Count = 1, Attr = 2 };
                    LookupPrivilegeValue(null, name, out p.Luid);
                    AdjustTokenPrivileges(token, false, ref p, 0, IntPtr.Zero, IntPtr.Zero);
                }
            }
            finally { CloseHandle(token); }
            foreach (int cmd in new[] { 2, 3, 4 }) // working sets, páginas modificadas, lista em espera
            {
                int c = cmd, status = NtSetSystemInformation(80, ref c, 4);
                if (status != 0) throw new Exception("O Windows recusou a limpeza da memória (0x" + status.ToString("X8") + ").");
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct BinInfo { public int Size; public long Bytes, Items; }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref BinInfo i);
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr h, string root, int flags);
        public static long BinSize() { var i = new BinInfo { Size = Marshal.SizeOf(typeof(BinInfo)) }; return SHQueryRecycleBin(null, ref i) == 0 ? i.Bytes : 0; }
        public static void EmptyBin() { SHEmptyRecycleBin(IntPtr.Zero, null, 7); }
    }
}
