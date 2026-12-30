using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using IOPath = System.IO.Path;

[assembly: AssemblyTitle("App Otimizador")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace WindowsBoost
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 1 && args[0] == "--shots") return new Ui().Shots(args[1], args.Length > 2 ? args[2] : null);
            if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run(args[1]);
            if (args.Length > 1 && args[0] == "--icon") { Ui.WriteIcon(args[1]); return 0; }

            if (!args.Contains("--leitura") && SingleInstance.ShowExisting()) return 0;
            if (!Sys.IsAdmin && !args.Contains("--leitura") && Elevate()) return 0;
            var app = new Application();
            app.DispatcherUnhandledException += (s, e) =>
            {
                Sys.Log("Erro: " + e.Exception);
                MessageBox.Show("Algo deu errado: " + e.Exception.Message, "App Otimizador");
                e.Handled = true;
            };
            var ui = new Ui();
            ui.PrepareData();
            if (Sys.IsAdmin) ui.StartTray(app); // sem permissão a RAM não pode ser limpa, então o app fecha normalmente
            return app.Run(ui.Window);
        }

        public static bool Elevate()
        {
            try { Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location) { UseShellExecute = true, Verb = "runas" }); return true; }
            catch (Win32Exception) { return false; } // permissão recusada: abre só para leitura
        }
    }

    class Ui
    {
        public readonly Window Window;
        readonly Dictionary<string, Func<UIElement>> pages = new Dictionary<string, Func<UIElement>>();
        readonly Dictionary<Tweak, bool> state = new Dictionary<Tweak, bool>();
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        List<Game> games = GameList.Load();
        Backup backup;
        bool busy, stateReady;
        string current;
        Action tick;
        HashSet<string> installed;
        TaskCompletionSource<bool> dialog;
        Tray tray;
        bool quitting, tipShown;

        T Find<T>(string n) where T : class { return (T)Window.FindName(n); }
        Brush B(string key) { return (Brush)Window.FindResource(key); }
        Style St(string key) { return (Style)Window.FindResource(key); }

        public Ui()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml")) Window = (Window)XamlReader.Load(s);
            Window.Icon = RenderIcon(64);

            Nav("Início", "M3,11 L12,3 L21,11 M5.5,9.5 V20.5 H18.5 V9.5", Home);
            Nav("Desempenho", "M13,2.5 L4.5,13.5 H11.5 L10.5,21.5 L19.5,10 H12.5 Z", () => TweakPage("Desempenho", "Deixa o Windows gastar menos com o que não é o seu jogo.", Catalog.Performance));
            Nav("Jogos", "M7,7 H17 C20,7 21.5,11 21.5,15.5 C21.5,18.5 18.5,18.5 17,16 L16,14.5 H8 L7,16 C5.5,18.5 2.5,18.5 2.5,15.5 C2.5,11 4,7 7,7 Z M7,11 H10 M8.5,9.5 V12.5 M16,11 H16.1", GamesPage);
            Nav("Placa de vídeo", "M2.5,6.5 H21.5 V16.5 H2.5 Z M6,16.5 V19.5 M10,16.5 V19.5 M18.2,11.5 A3.2,3.2 0 1 1 11.8,11.5 A3.2,3.2 0 1 1 18.2,11.5", GpuPage);
            Nav("Privacidade", "M12,2.5 L20,5.5 V11.5 C20,16.5 16.5,20 12,21.5 C7.5,20 4,16.5 4,11.5 V5.5 Z", () => TweakPage("Privacidade", "Menos coleta de dados, menos propaganda.", Catalog.Privacy));
            Nav("Serviços", "M4,7 H20 M4,12 H20 M4,17 H20 M8,5 V9 M16,10 V14 M10,15 V19", () => TweakPage("Serviços", "Partes do Windows que ficam rodando em segundo plano. Desligue só o que você não usa.", Catalog.Services));
            Nav("Aplicativos", "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z", AppsPage);
            Nav("Limpeza", "M4,6.5 H20 M9,6.5 V3.5 H15 V6.5 M6,6.5 L7,20.5 H17 L18,6.5 M10,10.5 V16.5 M14,10.5 V16.5", CleanPage);
            Nav("Scripts com risco", "M12,3.5 L22,20.5 H2 Z M12,10 V14.5 M12,17.3 V17.4", BrokenPage);
            Nav("Desfazer", "M4,9 H15 A5.5,5.5 0 0 1 15,20 H8 M8,5 L4,9 L8,13", UndoPage);

            foreach (string n in new[] { "MinBtn", "MaxBtn", "CloseBtn" }) Find<Button>(n).Content = Geometry.Parse((string)Find<Button>(n).Content);
            Find<Button>("MinBtn").Click += (s, e) => Window.WindowState = WindowState.Minimized;
            Find<Button>("MaxBtn").Click += (s, e) => Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            Find<Button>("CloseBtn").Click += (s, e) => Window.Close();
            Window.StateChanged += (s, e) => Find<Grid>("Root").Margin = new Thickness(Window.WindowState == WindowState.Maximized ? 7 : 0);
            Window.Closing += (s, e) => { if (busy) { e.Cancel = true; Toast("Espere a tarefa atual terminar antes de fechar."); return; } if (tray != null && !quitting) { e.Cancel = true; Window.Hide(); if (!tipShown) { tipShown = true; tray.Tip("Continuo aqui, ao lado do relógio. Clique no ícone para otimizar a RAM ou sair."); } } };
            Find<Button>("AdminBtn").Click += (s, e) => { if (Program.Elevate()) Window.Close(); };
            Find<Border>("AdminBox").Visibility = Sys.IsAdmin ? Visibility.Collapsed : Visibility.Visible;

            Find<Button>("DlgYes").Click += (s, e) => CloseDialog(true);
            Find<Button>("DlgNo").Click += (s, e) => CloseDialog(false);
            Window.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && dialog != null) { CloseDialog(false); e.Handled = true; } };
            toastTimer.Tick += (s, e) => { toastTimer.Stop(); Find<Border>("Toast").Visibility = Visibility.Collapsed; };

            var meter = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            meter.Tick += (s, e) => { if (tick != null && Window.IsVisible) tick(); };
            Window.Loaded += async (s, e) => { meter.Start(); await Refresh(); };
            Sys.Cpu();
            Go("Início");
        }

        // A pasta guarda valores que o app grava de volta como administrador, por isso só administradores escrevem nela.
        public void PrepareData()
        {
            if (Sys.IsAdmin)
            {
                var sec = new DirectorySecurity();
                sec.SetAccessRuleProtection(true, false);
                var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                foreach (var sid in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
                    sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
                sec.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
                Directory.CreateDirectory(Sys.DataDir);
                Directory.SetAccessControl(Sys.DataDir, sec);
            }
            backup = new Backup(IOPath.Combine(Sys.DataDir, "originais.json"));
            games = GameList.Load();
        }

        // ---------- Ícone ao lado do relógio ----------
        public void StartTray(Application app)
        {
            tray = new Tray(TrayRam, OpenWindow, Quit);
            tray.Show();
            app.SessionEnding += (s, e) => quitting = true; // não segura o desligamento do PC
            app.Exit += (s, e) => tray.Dispose();
            SingleInstance.Listen(() => Window.Dispatcher.BeginInvoke(new Action(OpenWindow)));
        }

        void OpenWindow()
        {
            Window.Show();
            if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
            Window.Activate();
        }

        void Quit()
        {
            if (busy) { OpenWindow(); Toast("Espere a tarefa atual terminar antes de sair."); return; }
            quitting = true; Window.Close();
        }

        async void TrayRam()
        {
            if (busy) { tray.Tip("Espere a tarefa atual terminar."); return; }
            tray.Tip(await FreeRamNow());
        }

        // ---------- Navegação ----------
        void Nav(string name, string icon, Func<UIElement> build)
        {
            pages[name] = build;
            var r = new RadioButton { Content = name, Tag = Geometry.Parse(icon), Style = St("Nav") };
            r.Checked += (s, e) => { if (current != name) Show(name); };
            Find<StackPanel>("NavList").Children.Add(r);
        }

        void Go(string name)
        {
            Show(name);
            foreach (RadioButton r in Find<StackPanel>("NavList").Children) if ((string)r.Content == name) r.IsChecked = true;
        }

        void Show(string name)
        {
            bool same = current == name;
            current = name; tick = null;
            Find<ContentControl>("Page").Content = pages[name]();
            if (!same) Find<ScrollViewer>("Scroll").ScrollToTop();
        }

        async Task Refresh()
        {
            var all = Catalog.All(games).ToList();
            var found = games;
            var result = await Task.Run(() => { GameList.Detect(found); return all.Select(t =>
            {
                try { return t.Available ? (bool?)t.IsActive() : null; }
                catch (Exception e) { Sys.Log("Não foi possível ler " + t.Id + ": " + e.Message); return false; }
            }).ToList(); });
            state.Clear();
            for (int i = 0; i < all.Count; i++) if (result[i] != null) state[all[i]] = result[i].Value;
            stateReady = true;
            Show(current);
        }

        // ---------- Execução ----------
        async Task<bool> Work(string doing, Action job, Func<string> done)
        {
            if (busy) { Toast("Espere a tarefa atual terminar."); return false; }
            busy = true;
            Mouse.OverrideCursor = Cursors.AppStarting;
            Toast(doing, true);
            string error = null;
            try { await Task.Run(job); } catch (Exception e) { error = e.Message; Sys.Log(doing + " Falhou: " + e.Message); }
            busy = false;
            Mouse.OverrideCursor = null;
            Toast(error == null ? done() : "Não deu certo: " + error.Trim());
            return error == null;
        }

        bool NeedAdmin()
        {
            if (Sys.IsAdmin) return false;
            Toast("Clique em Dar permissão, no canto inferior esquerdo, para poder mudar algo.");
            return true;
        }

        async Task SetTweak(Tweak t, bool on)
        {
            if (busy) { Toast("Espere a tarefa atual terminar."); Show(current); return; }
            if (NeedAdmin()) { Show(current); return; }
            if (on && t.Warn != null && !await Ask(t.Broken ? "Este script tem risco" : t.Title + "?", t.Warn, t.Broken ? "Ligar mesmo assim" : "Ligar")) { Show(current); return; }
            bool ok = await Work("Aplicando...", () => { if (on) t.Apply(backup); else t.Revert(backup); },
                () => (on ? "Ligado: " : "Desfeito: ") + t.Title + ".");
            if (ok) { Sys.Log((on ? "Ligou " : "Desfez ") + t.Id); if (t.Reboot) Find<Border>("RebootBox").Visibility = Visibility.Visible; }
            await Refresh();
        }

        async void ApplyRecommended()
        {
            if (NeedAdmin()) return;
            var todo = Recommended().Where(t => !state[t]).ToList();
            if (!await Ask("Ligar " + Plural(todo.Count, "ajuste", "ajustes") + "?", string.Join("\n", todo.Select(t => "•  " + t.Title)) + "\n\nDá para desfazer cada um depois.", "Ligar tudo", "Criar um ponto de restauração antes")) return;
            bool point = Find<CheckBox>("DlgCheck").IsChecked == true;
            var failed = new List<string>();
            int count = 0;
            await Work("Aplicando os ajustes recomendados...", () =>
            {
                if (point)
                    try { MakeRestorePoint(); }
                    catch (Exception e) { throw new Exception("o ponto de restauração não foi criado, então nada foi mudado. " + e.Message); }
                foreach (var t in todo)
                    try { t.Apply(backup); count++; Sys.Log("Ligou " + t.Id); }
                    catch (Exception e) { failed.Add(t.Title); Sys.Log("Falhou " + t.Id + ": " + e.Message); }
            }, () => failed.Count == 0 ? "Pronto. " + Plural(count, "ajuste ligado.", "ajustes ligados.") : Plural(count, "ligado", "ligados") + ". Não deu certo: " + string.Join(", ", failed) + ".");
            if (count > 0) Find<Border>("RebootBox").Visibility = Visibility.Visible;
            await Refresh();
        }

        static void MakeRestorePoint()
        {
            // O Windows aceita só um ponto por dia; zera esse intervalo durante a criação e depois devolve o valor.
            var freq = new RegOp("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestorePointCreationFrequency", 0, null);
            string old = freq.Capture();
            freq.Apply();
            try { Sys.PowerShell("Checkpoint-Computer -Description 'App Otimizador' -RestorePointType MODIFY_SETTINGS"); }
            finally { freq.Restore(old); }
        }

        List<Tweak> Recommended() { return Catalog.Performance.Concat(Catalog.Privacy).Concat(Catalog.Services).Where(t => t.Recommended && state.ContainsKey(t)).ToList(); }

        // ---------- Avisos ----------
        void Toast(string text, bool keep = false)
        {
            Find<TextBlock>("ToastText").Text = text;
            Find<Border>("Toast").Visibility = Visibility.Visible;
            toastTimer.Stop();
            if (!keep) toastTimer.Start();
        }

        Task<bool> Ask(string title, string text, string yes, string check = null)
        {
            Find<TextBlock>("DlgTitle").Text = title;
            Find<TextBlock>("DlgText").Text = text;
            Find<Button>("DlgYes").Content = yes;
            var c = Find<CheckBox>("DlgCheck");
            c.Visibility = check == null ? Visibility.Collapsed : Visibility.Visible;
            c.Content = check; c.IsChecked = check != null;
            Find<Grid>("Overlay").Visibility = Visibility.Visible;
            dialog = new TaskCompletionSource<bool>();
            Window.Dispatcher.BeginInvoke(new Action(() => Find<Button>("DlgNo").Focus()), DispatcherPriority.Input);
            return dialog.Task;
        }

        void CloseDialog(bool ok)
        {
            Find<Grid>("Overlay").Visibility = Visibility.Collapsed;
            var d = dialog; dialog = null;
            if (d != null) d.SetResult(ok);
        }

        // ---------- Peças ----------
        static string Plural(int n, string one, string many) { return n + " " + (n == 1 ? one : many); }

        static string Size(long b)
        {
            if (b >= 1L << 30) return (b / 1073741824.0).ToString("0.0") + " GB";
            return b >= 1L << 20 ? (b >> 20) + " MB" : (b >> 10) + " KB";
        }

        TextBlock Txt(string s, double size = 14, string color = "Text", bool display = false)
        {
            var t = new TextBlock { Text = s, FontSize = size, Foreground = B(color), TextWrapping = TextWrapping.Wrap };
            if (display) { t.FontFamily = (FontFamily)Window.FindResource("Display"); t.FontWeight = FontWeights.SemiBold; }
            return t;
        }

        static T At<T>(T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }

        Button Btn(string text, Action click, bool primary = false)
        {
            var b = new Button { Content = text, Style = St(primary ? "Primary" : "Quiet"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            b.Click += (s, e) => click();
            return b;
        }

        StackPanel PageBox(string title, string text)
        {
            var p = new StackPanel();
            p.Children.Add(Txt(title, 34, "Text", true));
            p.Children.Add(At(Txt(text, 15, "Muted"), 0, 4, 0, 24));
            return p;
        }

        Border Panel(UIElement child, double pad = 24) { return new Border { Background = B("Panel"), CornerRadius = new CornerRadius(12), Padding = new Thickness(pad), Child = child }; }

        // Linha com texto à esquerda e um controle à direita; as linhas dividem um painel só.
        Border Row(string title, string text, FrameworkElement right, bool first, params UIElement[] tags)
        {
            var d = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(right, Dock.Right);
            right.VerticalAlignment = VerticalAlignment.Center;
            d.Children.Add(At(right, 24, 0, 0, 0));
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var head = new WrapPanel();
            head.Children.Add(At(Txt(title, 15), 0, 0, 10, 0));
            foreach (var t in tags) head.Children.Add(t);
            left.Children.Add(head);
            if (!string.IsNullOrEmpty(text)) left.Children.Add(At(Txt(text, 13, "Muted"), 0, 3, 0, 0));
            d.Children.Add(left);
            return new Border { Child = d, Padding = new Thickness(24, 15, 24, 15), BorderBrush = B("Line"), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
        }

        Border Tag(string text, string color)
        {
            return new Border { BorderBrush = B(color), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center, Child = Txt(text, 12, color) };
        }

        CheckBox Switch(Tweak t)
        {
            var c = new CheckBox { Style = St("Switch"), IsChecked = state.ContainsKey(t) && state[t], IsEnabled = stateReady };
            AutomationProperties.SetName(c, t.Title);
            c.Click += async (s, e) => await SetTweak(t, c.IsChecked == true);
            return c;
        }

        FrameworkElement TweakList(IEnumerable<Tweak> list, bool showWarn = false)
        {
            var p = new StackPanel();
            foreach (var t in list.Where(x => !stateReady || state.ContainsKey(x)))
            {
                var tags = new List<UIElement>();
                if (t.Recommended) tags.Add(Tag("Recomendado", "Good"));
                if (t.Broken) tags.Add(Tag("Com risco", "Warn")); else if (t.Warn != null) tags.Add(Tag("Cuidado", "Warn"));
                if (t.Reboot) tags.Add(Tag("Pede reinício", "Muted"));
                var row = Row(t.Title, t.Text, Switch(t), p.Children.Count == 0, tags.ToArray());
                if (showWarn) ((StackPanel)((DockPanel)row.Child).Children[1]).Children.Add(At(Txt(t.Warn, 13, "Warn"), 0, 6, 0, 0));
                p.Children.Add(row);
            }
            return Panel(p, 0);
        }

        // ---------- Páginas ----------
        UIElement TweakPage(string title, string text, List<Tweak> list) { var p = PageBox(title, text); p.Children.Add(TweakList(list)); return p; }

        UIElement BrokenPage()
        {
            var p = PageBox("Scripts com risco", "Nenhum é recomendado: leia o aviso amarelo antes de ligar. Todos podem ser desfeitos.");
            p.Children.Add(TweakList(Catalog.Broken, true));
            return p;
        }

        FrameworkElement Meter(string name, out Action<double, string> set)
        {
            var g = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition());
            var val = Txt("", 14); val.HorizontalAlignment = HorizontalAlignment.Right;
            g.Children.Add(Txt(name, 14, "Muted")); g.Children.Add(val);
            var fill = new Border { Background = B("Good"), CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var track = new Border { Background = B("Raised"), CornerRadius = new CornerRadius(3), Height = 6, Margin = new Thickness(0, 7, 0, 0), Child = fill };
            Grid.SetRow(track, 1); g.Children.Add(track);
            double last = 0;
            track.SizeChanged += (s, e) => fill.Width = track.ActualWidth * last;
            set = (v, label) => { last = v; val.Text = label; fill.Width = track.ActualWidth * v; fill.Background = B(v > .85 ? "Accent" : "Good"); };
            return g;
        }

        Gauge gauge; double gaugeAt;

        UIElement Home()
        {
            var rec = Recommended();
            int on = rec.Count(t => state[t]);
            var p = PageBox("Seu PC", stateReady ? (on == rec.Count ? "Todos os ajustes recomendados estão ligados." : "Ainda dá para ligar " + Plural(rec.Count - on, "ajuste recomendado.", "ajustes recomendados.")) : "Lendo as configurações do Windows...");

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Conta-giros
            var dial = new Grid { Width = 250, Height = 226, HorizontalAlignment = HorizontalAlignment.Center };
            gauge = new Gauge { Width = 250, Height = 250, VerticalAlignment = VerticalAlignment.Top };
            gauge.Go(gaugeAt, false);
            if (stateReady) { gaugeAt = rec.Count == 0 ? 0 : (double)on / rec.Count; gauge.Go(gaugeAt, true); }
            dial.Children.Add(gauge);
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
            var num = Txt(stateReady ? on.ToString() : "...", 68, "Text", true); num.HorizontalAlignment = HorizontalAlignment.Center; num.LineHeight = 70; num.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            var sub = Txt(stateReady ? "de " + rec.Count + " ligados" : "", 15, "Muted"); sub.HorizontalAlignment = HorizontalAlignment.Center;
            mid.Children.Add(num); mid.Children.Add(sub); dial.Children.Add(mid);
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(dial);
            var go = Btn(stateReady && on == rec.Count ? "Tudo ligado" : "Ligar recomendados", ApplyRecommended, true);
            go.IsEnabled = stateReady && on < rec.Count; go.HorizontalAlignment = HorizontalAlignment.Center; go.FontSize = 15; go.Padding = new Thickness(28, 12, 28, 12);
            left.Children.Add(At(go, 0, 8, 0, 0));
            g.Children.Add(At(Panel(left), 0, 0, 8, 0));

            // Peças do PC
            var right = new StackPanel();
            right.Children.Add(Txt("Agora", 20, "Text", true));
            Action<double, string> cpu, ram;
            right.Children.Add(Meter("Processador", out cpu));
            right.Children.Add(Meter("Memória", out ram));
            right.Children.Add(new Border { Height = 1, Background = B("Line"), Margin = new Thickness(0, 22, 0, 6) });
            foreach (var kv in Specs())
            {
                var d = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
                var k = Txt(kv.Key, 13, "Muted"); k.Width = 96; DockPanel.SetDock(k, Dock.Left);
                d.Children.Add(k); d.Children.Add(Txt(kv.Value, 13)); right.Children.Add(d);
            }
            var rp = Panel(right); Grid.SetColumn(rp, 1); g.Children.Add(At(rp, 8, 0, 0, 0));
            p.Children.Add(g);
            tick = () => { double c = Sys.Cpu(), u, t; Sys.Memory(out u, out t); cpu(c, (c * 100).ToString("0") + "%"); ram(u / t, u.ToString("0.0") + " de " + t.ToString("0") + " GB"); };
            tick();

            var quick = new StackPanel();
            quick.Children.Add(Row("Ponto de restauração", "Uma cópia das configurações do Windows, para voltar atrás se precisar.", Btn("Criar ponto", RestorePoint), true));
            quick.Children.Add(Row("Memória RAM", "Esvazia o cache. Ajuda se um jogo acabou de travar por falta de memória.", Btn("Otimizar RAM", FreeRam), false));
            p.Children.Add(At(Panel(quick, 0), 0, 16, 0, 0));
            return p;
        }

        static Dictionary<string, string> Specs()
        {
            var d = new Dictionary<string, string>();
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                d["Processador"] = k == null ? "Não identificado" : Convert.ToString(k.GetValue("ProcessorNameString")).Trim();
            d["Vídeo"] = Catalog.Gpus.Count == 0 ? "Não identificada" : string.Join("\n", Catalog.Gpus);
            using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                int build; int.TryParse(Convert.ToString(k.GetValue("CurrentBuild")), out build);
                string name = Convert.ToString(k.GetValue("ProductName"));
                d["Sistema"] = (build >= 22000 ? name.Replace("Windows 10", "Windows 11") : name) + " " + k.GetValue("DisplayVersion");
            }
            var c = new DriveInfo(IOPath.GetPathRoot(Environment.SystemDirectory));
            d["Disco " + c.Name.Substring(0, 2)] = Size(c.AvailableFreeSpace) + " livres de " + Size(c.TotalSize);
            return d;
        }

        async void RestorePoint()
        {
            if (NeedAdmin()) return;
            await Work("Criando o ponto de restauração. Pode levar um minuto...", MakeRestorePoint, () => "Ponto de restauração criado.");
        }

        async void FreeRam() { if (!NeedAdmin()) await FreeRamNow(); }

        async Task<string> FreeRamNow()
        {
            double before, after = 0, total; Sys.Memory(out before, out total);
            string done = null;
            await Work("Otimizando a RAM...", () => { Sys.FreeMemory(); double t; Sys.Memory(out after, out t); },
                () => done = before - after > .05 ? "RAM em uso: de " + before.ToString("0.0") + " para " + after.ToString("0.0") + " GB." : "Cache esvaziado. A RAM em uso já estava no mínimo.");
            return done ?? "Não deu certo otimizar a RAM. Abra o app e tente de novo.";
        }

        string gameQuery = "";

        UIElement GamesPage()
        {
            var p = PageBox("Jogos", "Ligue o jogo e o Windows dá prioridade alta a ele sempre que abrir.");
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
            var add = Btn("Adicionar outro jogo", AddGame); DockPanel.SetDock(add, Dock.Right);
            bar.Children.Add(At(add, 12, 0, 0, 0));
            var box = new TextBox { Style = St("Search"), Text = gameQuery, Tag = "Procurar jogo" };
            AutomationProperties.SetName(box, "Procurar jogo");
            bar.Children.Add(box);
            p.Children.Add(bar);
            var host = new StackPanel(); p.Children.Add(host);
            box.TextChanged += (s, e) => { gameQuery = box.Text; FillGames(host); };
            FillGames(host);
            return p;
        }

        void FillGames(StackPanel host)
        {
            host.Children.Clear();
            string q = gameQuery.Trim();
            var ci = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
            var opt = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
            var hits = games.Where(g => ci.IndexOf(g.Name, q, opt) >= 0).ToList();
            if (hits.Count == 0) { host.Children.Add(Panel(Txt("Nenhum jogo com esse nome. Clique em Adicionar outro jogo e escolha o .exe dele.", 14, "Muted"))); return; }

            var mine = hits.Where(g => g.Installed).ToList();
            var rest = hits.Where(g => !g.Installed).ToList();
            if (mine.Count > 0)
            {
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
                var off = mine.Where(g => state.ContainsKey(g.Tweak) && !state[g.Tweak]).ToList();
                var all = Btn(off.Count == 0 ? "Todos ligados" : "Ligar todos", () => TurnOnGames(off), true); all.IsEnabled = stateReady && off.Count > 0;
                DockPanel.SetDock(all, Dock.Right); head.Children.Add(all);
                var t = Txt("No seu PC", 20, "Text", true); t.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(t);
                host.Children.Add(head);
                host.Children.Add(At(GameGrid(mine), -5, -5, -5, 23));
            }
            else if (q == "") host.Children.Add(At(Panel(Txt(stateReady ? "Não achei nenhum destes jogos instalado. Escolha na lista abaixo ou adicione o seu." : "Procurando seus jogos...", 14, "Muted")), 0, 0, 0, 28));
            if (rest.Count > 0)
            {
                host.Children.Add(At(Txt("Outros jogos", 20, "Text", true), 0, 0, 0, 12));
                host.Children.Add(GameGrid(rest));
            }
        }

        // Duas colunas: o cartão inteiro liga e desliga o jogo.
        FrameworkElement GameGrid(List<Game> list)
        {
            var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-5) };
            foreach (var g in list)
            {
                var gg = g;
                var d = new DockPanel();
                var sw = Switch(g.Tweak); DockPanel.SetDock(sw, Dock.Right); d.Children.Add(sw);
                if (g.Custom) { var x = Btn("Tirar", () => RemoveGame(gg)); x.Padding = new Thickness(10, 4, 10, 4); x.FontSize = 13; DockPanel.SetDock(x, Dock.Right); d.Children.Add(At(x, 8, 0, 12, 0)); }
                var name = Txt(g.Name, 15); name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(0, 0, 12, 0); d.Children.Add(name);
                var card = new Border { Child = d, Background = B("Panel"), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 13, 16, 13), Margin = new Thickness(5), Cursor = Cursors.Hand, ToolTip = string.Join("\n", g.Exes) };
                card.MouseEnter += (s, e) => card.Background = B("Raised");
                card.MouseLeave += (s, e) => card.Background = B("Panel");
                card.MouseLeftButtonUp += async (s, e) => { if (e.Handled || !sw.IsEnabled) return; sw.IsChecked = sw.IsChecked != true; await SetTweak(gg.Tweak, sw.IsChecked == true); };
                grid.Children.Add(card);
            }
            return grid;
        }

        async void TurnOnGames(List<Game> list)
        {
            if (NeedAdmin()) return;
            await Work("Ligando...", () => { foreach (var g in list) { g.Tweak.Apply(backup); Sys.Log("Ligou " + g.Tweak.Id); } }, () => Plural(list.Count, "jogo com prioridade alta.", "jogos com prioridade alta."));
            await Refresh();
        }

        async void AddGame()
        {
            if (NeedAdmin()) return;
            var f = new OpenFileDialog { Title = "Escolha o .exe do jogo", Filter = "Programas (*.exe)|*.exe" };
            if (f.ShowDialog(Window) != true) return;
            string exe = IOPath.GetFileName(f.FileName);
            if (games.Any(g => g.Exes.Contains(exe, StringComparer.OrdinalIgnoreCase))) { Toast(exe + " já está na lista."); return; }
            File.AppendAllLines(GameList.File, new[] { exe });
            games = GameList.Load();
            await Refresh();
            Toast(exe + " entrou na lista. Agora é só ligar.");
        }

        async void RemoveGame(Game g)
        {
            if (NeedAdmin()) return;
            if (!await Work("Removendo...", () =>
            {
                g.Tweak.Revert(backup);
                File.WriteAllLines(GameList.File, File.ReadAllLines(GameList.File).Where(l => !g.Exes.Contains(l, StringComparer.OrdinalIgnoreCase)).ToArray());
            }, () => g.Name + " saiu da lista e voltou à prioridade normal.")) return;
            games = GameList.Load();
            await Refresh();
        }

        UIElement GpuPage()
        {
            var p = PageBox("Placa de vídeo", Catalog.Gpus.Count == 0 ? "Nenhuma placa identificada." : string.Join(" e ", Catalog.Gpus) + ". Ligue um ajuste por vez e teste.");
            p.Children.Add(TweakList(Catalog.Gpu));
            var links = new StackPanel();
            foreach (var v in new[] { new[] { "NVIDIA", "https://www.nvidia.com/pt-br/drivers/", "NVIDIA" }, new[] { "AMD", "https://www.amd.com/pt/support/download/drivers.html", "AMD|Radeon" }, new[] { "Intel", "https://www.intel.com.br/content/www/br/pt/download-center/home.html", "Intel" } })
            {
                if (Catalog.Gpus.Count > 0 && !Catalog.Gpus.Any(g => v[2].Split('|').Any(x => g.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0))) continue;
                string url = v[1];
                links.Children.Add(Row("Driver " + v[0], "Abre a página oficial. Driver atualizado costuma render mais que qualquer ajuste.", Btn("Abrir site", () => Open(url)), links.Children.Count == 0));
            }
            if (links.Children.Count > 0) p.Children.Add(At(Panel(links, 0), 0, 16, 0, 0));
            return p;
        }

        static void Open(string what) { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); }

        UIElement AppsPage()
        {
            var p = PageBox("Aplicativos", "Apps que vêm com o Windows. Marque os que você não usa. Dá para reinstalar pela Microsoft Store.");
            if (installed == null) { p.Children.Add(Panel(Txt("Procurando aplicativos instalados...", 14, "Muted"))); LoadApps(); return p; }
            var here = Catalog.Apps.Where(a => installed.Contains(a.Package)).ToList();
            if (here.Count == 0) { p.Children.Add(Panel(Txt("Nenhum dos apps que o pacote remove está instalado. Seu Windows já está limpo.", 14, "Muted"))); return p; }

            var picked = new HashSet<StoreApp>();
            var grid = new UniformGrid { Columns = 2 };
            Button go = null;
            go = Btn("Remover marcados", () => RemoveApps(picked.ToList()), true); go.IsEnabled = false;
            foreach (var a in here)
            {
                var app = a;
                var text = new StackPanel(); text.Children.Add(Txt(a.Name, 14));
                if (a.Note != "") text.Children.Add(Txt(a.Note, 13, "Muted"));
                var c = new CheckBox { Style = St("Check"), Content = text, Margin = new Thickness(0, 9, 16, 9), MinHeight = 24 };
                AutomationProperties.SetName(c, a.Name);
                c.Click += (s, e) => { if (c.IsChecked == true) picked.Add(app); else picked.Remove(app); go.IsEnabled = picked.Count > 0; go.Content = picked.Count == 0 ? "Remover marcados" : "Remover " + Plural(picked.Count, "aplicativo", "aplicativos"); };
                grid.Children.Add(c);
            }
            p.Children.Add(Panel(grid));
            p.Children.Add(At(go, 0, 16, 0, 0));
            return p;
        }

        async void LoadApps()
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { string o = await Task.Run(() => Sys.PowerShell("(Get-AppxPackage).Name")); foreach (var l in o.Split('\n')) found.Add(l.Trim()); }
            catch (Exception e) { Toast("Não consegui listar os aplicativos: " + e.Message); return; }
            installed = found;
            if (current == "Aplicativos") Show(current);
        }

        async void RemoveApps(List<StoreApp> apps)
        {
            if (NeedAdmin()) return;
            if (!await Ask("Remover " + Plural(apps.Count, "aplicativo", "aplicativos") + "?", string.Join(", ", apps.Select(a => a.Name)) + "." + string.Concat(apps.Where(a => a.Warn != null).Select(a => "\n\nCuidado com " + a.Name + ": " + char.ToLower(a.Warn[0]) + a.Warn.Substring(1) + ".")) + "\n\nOs dados salvos dentro deles também são apagados. Esta parte não entra no botão Desfazer: para ter um app de volta, instale pela Microsoft Store.", apps.Any(a => a.Warn != null) ? "Remover mesmo assim" : "Remover")) return;
            var failed = new List<string>();
            await Work("Removendo...", () =>
            {
                foreach (var a in apps)
                    try { Sys.PowerShell("Get-AppxPackage -Name '" + a.Package + "' | Remove-AppxPackage"); Sys.Log("Removeu " + a.Package); }
                    catch (Exception e) { failed.Add(a.Name); Sys.Log("Falhou " + a.Package + ": " + e.Message); }
            }, () => failed.Count == 0 ? "Pronto, removido." : "Não deu para remover: " + string.Join(", ", failed) + ".");
            installed = null;
            if (current == "Aplicativos") Show(current);
        }

        UIElement CleanPage()
        {
            var p = PageBox("Limpeza", "Libera espaço em disco. Arquivos em uso são pulados.");
            var list = new StackPanel();
            var picks = new Dictionary<CleanTarget, CheckBox>();
            foreach (var t in Catalog.Clean)
            {
                var target = t;
                var size = Txt("Medindo...", 15, "Muted");
                var c = new CheckBox { Style = St("Check"), IsChecked = t.Default, Padding = new Thickness(0) };
                var text = new StackPanel(); text.Children.Add(Txt(t.Title, 15)); text.Children.Add(At(Txt(t.Text, 13, "Muted"), 0, 3, 0, 0));
                c.Content = text; AutomationProperties.SetName(c, t.Title); picks[t] = c;
                var d = new DockPanel(); DockPanel.SetDock(size, Dock.Right); size.VerticalAlignment = VerticalAlignment.Center;
                d.Children.Add(size); d.Children.Add(c);
                list.Children.Add(new Border { Child = d, Padding = new Thickness(24, 15, 24, 15), BorderBrush = B("Line"), BorderThickness = new Thickness(0, list.Children.Count == 0 ? 0 : 1, 0, 0) });
                Measure(target, size);
            }
            p.Children.Add(Panel(list, 0));
            p.Children.Add(At(Btn("Limpar marcados", () => CleanNow(picks.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToList()), true), 0, 16, 0, 28));

            var fix = new StackPanel();
            fix.Children.Add(Row("Reparar o Windows", "Procura arquivos do sistema corrompidos e conserta. Abre uma janela preta e leva de 10 a 40 minutos.", Btn("Reparar", Repair), true));
            fix.Children.Add(Row("Limpar cache de DNS", "Resolve sites que não abrem depois de trocar de internet ou de DNS.", Btn("Limpar DNS", FlushDns), false));
            p.Children.Add(Panel(fix, 0));
            return p;
        }

        async void Measure(CleanTarget t, TextBlock label)
        {
            long n = await Task.Run(() => t.Measure());
            label.Text = n < 1024 ? "Vazio" : Size(n); label.Foreground = B(n < 1024 ? "Muted" : "Text");
        }

        async void CleanNow(List<CleanTarget> targets)
        {
            if (targets.Count == 0) { Toast("Marque pelo menos um item."); return; }
            if (NeedAdmin()) return;
            if (!await Ask("Apagar os itens marcados?", string.Join("\n", targets.Select(t => "•  " + t.Title)) + "\n\nEstes arquivos são apagados de vez.", "Apagar")) return;
            long freed = 0;
            await Work("Limpando...", () => { foreach (var t in targets) freed += t.Clean(); }, () => freed < 1024 ? "Não havia nada para apagar." : "Pronto. " + Size(freed) + " liberados.");
            if (current == "Limpeza") Show(current);
        }

        async void FlushDns() { await Work("Limpando...", () => Sys.Check("ipconfig.exe", "/flushdns"), () => "Cache de DNS limpo."); }

        async void Repair()
        {
            if (NeedAdmin()) return;
            if (!await Ask("Reparar o Windows?", "Você pode continuar usando o PC, mas não feche a janela preta até terminar.", "Reparar")) return;
            string dir = Environment.SystemDirectory;
            Process.Start(new ProcessStartInfo(IOPath.Combine(dir, "cmd.exe"), "/k \"title Reparar o Windows & \"" + dir + "\\dism.exe\" /online /cleanup-image /restorehealth & \"" + dir + "\\sfc.exe\" /scannow\"") { UseShellExecute = false });
        }

        UIElement UndoPage()
        {
            var p = PageBox("Desfazer", "Antes de mudar algo, o app guarda o valor que estava no seu PC. Aqui você volta a ele.");
            var list = Changed();
            if (list.Count == 0) { p.Children.Add(Panel(Txt("Nada para desfazer. Os ajustes que você ligar aparecem aqui.", 14, "Muted"))); return p; }
            var box = new StackPanel();
            foreach (var t in list) { var tt = t; box.Children.Add(Row(t.Id.StartsWith("game-") ? "Prioridade: " + t.Title : t.Title, t.Text, Btn("Desfazer", async () => await SetTweak(tt, false)), box.Children.Count == 0)); }
            p.Children.Add(Panel(box, 0));
            p.Children.Add(At(Btn("Desfazer tudo", UndoAll, true), 0, 16, 0, 0));
            return p;
        }

        List<Tweak> Changed()
        {
            if (backup == null) return new List<Tweak>();
            return Catalog.All(games).Where(t => t.HasBackup(backup)).ToList();
        }

        async void UndoAll()
        {
            if (NeedAdmin()) return;
            var list = Changed();
            if (!await Ask("Desfazer " + Plural(list.Count, "ajuste", "ajustes") + "?", "As configurações voltam a ser como eram antes do app.", "Desfazer tudo")) return;
            var failed = new List<string>();
            await Work("Desfazendo...", () =>
            {
                foreach (var t in list)
                    try { t.Revert(backup); Sys.Log("Desfez " + t.Id); }
                    catch (Exception e) { failed.Add(t.Title); Sys.Log("Falhou desfazer " + t.Id + ": " + e.Message); }
            }, () => failed.Count == 0 ? "Tudo de volta como era." : "Não deu para desfazer: " + string.Join(", ", failed) + ".");
            Find<Border>("RebootBox").Visibility = Visibility.Visible;
            await Refresh();
        }

        // ---------- Ícone e fotos das telas (uso interno do build) ----------
        static BitmapSource RenderIcon(int px)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                double k = px / 24.0;
                dc.PushTransform(new ScaleTransform(k, k));
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x23, 0x32)), null, new Rect(0, 0, 24, 24), 5.5, 5.5);
                var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x7D, 0x5C)), 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawGeometry(null, pen, Geometry.Parse("M6,17 A7.5,7.5 0 1 1 18,17 M12,13.2 L15.4,9.8"));
            }
            var b = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b;
        }

        static byte[] Png(BitmapSource b) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); } }

        public static void WriteIcon(string file)
        {
            var sizes = new[] { 16, 24, 32, 48, 256 };
            var imgs = sizes.Select(s => Png(RenderIcon(s))).ToList();
            using (var w = new BinaryWriter(File.Create(file)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int off = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] % 256)); w.Write((byte)(sizes[i] % 256)); w.Write((short)0); w.Write((short)1); w.Write((short)32);
                    w.Write(imgs[i].Length); w.Write(off); off += imgs[i].Length;
                }
                foreach (var i in imgs) w.Write(i);
            }
        }

        public int Shots(string dir, string only)
        {
            Directory.CreateDirectory(dir);
            Window.WindowStartupLocation = WindowStartupLocation.Manual; Window.Left = -3000; Window.Top = 0; Window.ShowInTaskbar = false; Window.ShowActivated = false;
            Window.ContentRendered += async (s, e) =>
            {
                int n = 0;
                Action<string> snap = name =>
                {
                    var root = Find<Grid>("Root"); root.UpdateLayout();
                    var b = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32); b.Render(root);
                    File.WriteAllBytes(IOPath.Combine(dir, (n++).ToString("00") + "-" + name + ".png"), Png(b));
                };
                while (!stateReady) await Task.Delay(200);
                if (only == "bandeja")
                {
                    using (var t = new Tray(() => { }, () => { }, () => { }))
                    {
                        t.Menu.Show(-3000, 0); await Task.Delay(300);
                        using (var bmp = new System.Drawing.Bitmap(t.Menu.Width, t.Menu.Height)) { t.Menu.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height)); bmp.Save(IOPath.Combine(dir, "bandeja.png")); }
                    }
                    Window.Close(); return;
                }
                if (only != null) { Go(only); await Task.Delay(1700); snap(only); gameQuery = "dea"; Show(only); await Task.Delay(300); snap(only + "-busca"); Window.Close(); return; }
                foreach (string name in pages.Keys.ToList()) { Go(name); await Task.Delay(name == "Aplicativos" || name == "Limpeza" ? 9000 : 1700); snap(name); }
                Find<ScrollViewer>("Scroll").ScrollToTop(); Go("Scripts com risco");
                var ask = Ask("Este script tem risco", Catalog.Broken[2].Warn, "Ligar mesmo assim"); await Task.Delay(400); snap("dialogo"); CloseDialog(false); await ask;
                Window.Width = 900; Window.Height = 600; Go("Início"); await Task.Delay(1500); snap("inicio-pequeno");
                Window.Close();
            };
            return new Application().Run(Window);
        }
    }

    // Testa ligar/desfazer numa chave de registro e numa pasta só de teste, sem tocar nas configurações reais.
    static class SelfTest
    {
        public static int Run(string dir)
        {
            const string root = @"Software\WindowsBoostTeste";
            var log = new List<string>(); int fail = 0;
            Action<string, bool> check = (n, ok) => { log.Add((ok ? "OK    " : "FALHA ") + n); if (!ok) fail++; };
            Directory.CreateDirectory(dir);
            Registry.CurrentUser.DeleteSubKeyTree(root, false);
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(root)) { k.SetValue("d", 7, RegistryValueKind.DWord); k.SetValue("s", "antes"); k.SetValue("b", new byte[] { 1, 2 }); k.SetValue("q", 5L, RegistryValueKind.QWord); }
                var file = IOPath.Combine(dir, "originais.json"); File.Delete(file);
                var bk = new Backup(file);
                var t = new Tweak { Ops = { new RegOp("HKCU", root, "d", -1, 0), new RegOp("HKCU", root, "s", "depois", null), new RegOp("HKCU", root, "b", new byte[] { 9 }, null), new RegOp("HKCU", root, "novo", 1, null), new RegOp("HKCU", root + @"\jogo.exe\PerfOptions", "x", 3, null) } };
                check("começa desligado", !t.IsActive());
                t.Apply(bk); check("liga", t.IsActive());
                bk = new Backup(file); check("backup sobrevive a fechar o app", t.HasBackup(bk));
                t.Revert(bk);
                using (var k = Registry.CurrentUser.OpenSubKey(root))
                {
                    check("número volta", Equals(k.GetValue("d"), 7)); check("texto volta", Equals(k.GetValue("s"), "antes"));
                    check("binário volta", ((byte[])k.GetValue("b")).SequenceEqual(new byte[] { 1, 2 }));
                    check("valor novo some", k.GetValue("novo") == null); check("chave nova some", k.OpenSubKey("jogo.exe") == null);
                }
                check("backup limpo", !t.HasBackup(bk));
                var bad = new Tweak { Ops = { new RegOp("HKCU", root, "d", 1, 0), new RegOp("HKCU", root, "q", 1, null) } };
                bool threw = false; try { bad.Apply(bk); } catch { threw = true; }
                using (var k = Registry.CurrentUser.OpenSubKey(root)) check("falha no meio desfaz o resto", threw && Equals(k.GetValue("d"), 7) && Equals(k.GetValue("q"), 5L) && !bad.HasBackup(bk));

                string old = IOPath.Combine(dir, "limpar"), keep = IOPath.Combine(dir, "manter"); Directory.CreateDirectory(old); Directory.CreateDirectory(keep);
                File.WriteAllText(IOPath.Combine(keep, "a.txt"), "x"); File.WriteAllText(IOPath.Combine(old, "novo.tmp"), "x"); File.WriteAllText(IOPath.Combine(old, "velho.tmp"), "x");
                File.SetCreationTime(IOPath.Combine(old, "velho.tmp"), DateTime.Now.AddDays(-3)); File.SetLastWriteTime(IOPath.Combine(old, "velho.tmp"), DateTime.Now.AddDays(-3));
                string link = IOPath.Combine(old, "atalho"); if (!Directory.Exists(link)) Sys.Run("cmd.exe", "/c mklink /J \"" + link + "\" \"" + keep + "\"");
                check("atalho de teste criado", Directory.Exists(link));
                new CleanTarget { MinHours = 24, Dirs = new[] { old } }.Clean();
                check("limpeza apaga o velho", !File.Exists(IOPath.Combine(old, "velho.tmp"))); check("limpeza mantém o recente", File.Exists(IOPath.Combine(old, "novo.tmp")));
                new CleanTarget { Dirs = new[] { old } }.Clean();
                check("limpeza não segue atalho de pasta", File.Exists(IOPath.Combine(keep, "a.txt")));

                var ids = Catalog.All(GameList.Load()).Select(x => x.Id).ToList(); check("ids únicos", ids.Distinct().Count() == ids.Count);
                check("todo script com risco tem aviso", Catalog.Broken.All(x => x.Broken && !string.IsNullOrEmpty(x.Warn) && !x.Recommended));
                check("nome de jogo inválido é recusado", !GameList.ValidExe(@"..\x.exe") && GameList.ValidExe("meu jogo.exe"));
            }
            catch (Exception e) { log.Add("ERRO " + e); fail++; }
            finally { Registry.CurrentUser.DeleteSubKeyTree(root, false); }
            File.WriteAllLines(IOPath.Combine(dir, "resultado.txt"), log);
            return fail;
        }
    }
}
