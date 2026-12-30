using System;
using System.Drawing;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace WindowsBoost
{
    // Ícone ao lado do relógio, com o menu Otimizar RAM / Abrir / Sair.
    class Tray : IDisposable
    {
        readonly NotifyIcon icon;
        public readonly ContextMenuStrip Menu;

        public Tray(Action freeRam, Action open, Action quit)
        {
            Menu = new ContextMenuStrip { ShowImageMargin = false, BackColor = Dark.Back, ForeColor = Dark.Text, Font = new Font("Segoe UI", 10f), Renderer = new ToolStripProfessionalRenderer(new Dark()) { RoundedEdges = false } };
            var usage = new ToolStripLabel { ForeColor = Dark.Muted, Margin = new Padding(0, 4, 0, 4) };
            Menu.Items.Add(usage);
            Add("Otimizar RAM", freeRam).Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            Menu.Items.Add(new ToolStripSeparator());
            Add("Abrir o App Otimizador", open);
            Add("Sair", quit);
            Action measure = () => { double used, total; Sys.Memory(out used, out total); usage.Text = "RAM em uso: " + used.ToString("0.0") + " de " + total.ToString("0.0") + " GB"; };
            measure();
            Menu.Opening += (s, e) => measure();

            icon = new NotifyIcon { Text = "App Otimizador", Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location), ContextMenuStrip = Menu };
            // O Windows só abre o menu no botão direito; aqui o esquerdo abre também.
            var show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
            icon.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left) { if (show != null) show.Invoke(icon, null); else open(); } };
        }

        ToolStripItem Add(string text, Action click)
        {
            var i = new ToolStripMenuItem(text) { ForeColor = Dark.Text, Padding = new Padding(0, 4, 0, 4) };
            i.Click += (s, e) => click();
            Menu.Items.Add(i);
            return i;
        }

        public void Show() { icon.Visible = true; }
        public void Tip(string text) { icon.ShowBalloonTip(5000, "App Otimizador", text, ToolTipIcon.None); }
        public void Dispose() { icon.Visible = false; icon.Dispose(); Menu.Dispose(); }

        class Dark : ProfessionalColorTable
        {
            public static readonly Color Back = Color.FromArgb(0x2A, 0x23, 0x32), Hover = Color.FromArgb(0x4A, 0x3E, 0x57), Line = Color.FromArgb(0x3D, 0x34, 0x48), Text = Color.FromArgb(0xF6, 0xF1, 0xF8), Muted = Color.FromArgb(0xB4, 0xA9, 0xBF);
            public override Color ToolStripDropDownBackground { get { return Back; } }
            public override Color MenuBorder { get { return Line; } }
            public override Color MenuItemBorder { get { return Hover; } }
            public override Color MenuItemSelected { get { return Hover; } }
            public override Color MenuItemSelectedGradientBegin { get { return Hover; } }
            public override Color MenuItemSelectedGradientEnd { get { return Hover; } }
            public override Color SeparatorDark { get { return Line; } }
            public override Color SeparatorLight { get { return Line; } }
        }
    }

    // Abrir o app de novo mostra a janela do que já está ao lado do relógio, em vez de abrir outro.
    static class SingleInstance
    {
        const string Name = @"Local\AppOtimizador.Abrir";
        static EventWaitHandle signal;

        public static bool ShowExisting()
        {
            try { using (var e = EventWaitHandle.OpenExisting(Name, EventWaitHandleRights.Modify)) { e.Set(); return true; } }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public static void Listen(Action open)
        {
            // O app roda como administrador; a permissão deixa a abertura comum avisar este aqui.
            var sec = new EventWaitHandleSecurity();
            sec.AddAccessRule(new EventWaitHandleAccessRule(WindowsIdentity.GetCurrent().User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            sec.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize, AccessControlType.Allow));
            bool isNew;
            signal = new EventWaitHandle(false, EventResetMode.AutoReset, Name, out isNew, sec);
            ThreadPool.RegisterWaitForSingleObject(signal, (s, t) => open(), null, Timeout.Infinite, false);
        }
    }
}
