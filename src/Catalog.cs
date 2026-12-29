using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace WindowsBoost
{
    class StoreApp { public string Name, Package, Note, Warn; }

    // Os ajustes do pacote original. É aqui que se adiciona ou muda um ajuste.
    static class Catalog
    {
        const string CV = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";
        const string Pol = @"SOFTWARE\Policies\Microsoft\Windows\";
        const string Ctl = @"SYSTEM\CurrentControlSet\Control\";
        const string Mm = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        const string Ifeo = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\";
        const string GpuClass = Ctl + @"Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        static Op R(string root, string path, string name, object value, object def) { return new RegOp(root, path, name, value, def); }
        static Op S(string name, string def) { return new ServiceOp(name, def); }
        static Op Prio(string exe) { return R("HKLM", Ifeo + exe + @"\PerfOptions", "CpuPriorityClass", 3, null); }

        static Tweak T(string id, string title, string text, params Op[] ops) { return new Tweak { Id = id, Title = title, Text = text, Ops = ops.ToList() }; }
        static Tweak Rec(this Tweak t) { t.Recommended = true; return t; }
        static Tweak Boot(this Tweak t) { t.Reboot = true; return t; }
        static Tweak Warn(this Tweak t, string w) { t.Warn = w; return t; }
        static Tweak Bad(this Tweak t, string w) { t.Broken = true; t.Warn = w; return t; }

        public static readonly List<Tweak> Performance = new List<Tweak>
        {
            T("gamedvr", "Desligar gravação em segundo plano", "O Game DVR grava a tela enquanto você joga. Desligar libera GPU e CPU.",
                R("HKCU", @"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                R("HKCU", CV + "GameDVR", "AppCaptureEnabled", 0, 1),
                R("HKLM", Pol + "GameDVR", "AllowGameDVR", 0, null)).Rec(),
            T("power", "Plano de energia de alto desempenho", "Mantém o processador em frequência alta. Em notebook, gasta mais bateria.", new PowerPlanOp()).Rec(),
            T("games", "Priorizar jogos no agendador", "Dá mais prioridade de CPU, GPU e disco às tarefas marcadas como jogo.",
                R("HKLM", Mm + @"\Tasks\Games", "GPU Priority", 8, 8),
                R("HKLM", Mm + @"\Tasks\Games", "Priority", 6, 2),
                R("HKLM", Mm + @"\Tasks\Games", "Scheduling Category", "High", "Medium"),
                R("HKLM", Mm + @"\Tasks\Games", "SFIO Priority", "High", "Normal")).Rec().Boot(),
            T("foreground", "Priorizar a janela em uso", "O programa que está na frente recebe mais tempo de processador.",
                R("HKLM", Ctl + "PriorityControl", "Win32PrioritySeparation", 38, 2)).Rec(),
            T("network", "Tirar o limite de rede em multimídia", "O Windows segura a rede quando há áudio ou vídeo tocando. Isto remove o limite.",
                R("HKLM", Mm, "NetworkThrottlingIndex", -1, 10)).Rec().Boot(),
            T("lastaccess", "Não registrar o último acesso a arquivos", "Evita uma gravação no disco sempre que um arquivo é lido.",
                R("HKLM", Ctl + "FileSystem", "NtfsDisableLastAccessUpdate", 1, unchecked((int)0x80000002))).Rec().Boot(),
            T("transparency", "Desligar transparência", "Remove o efeito de vidro da barra de tarefas e do menu Iniciar.",
                R("HKCU", CV + @"Themes\Personalize", "EnableTransparency", 0, 1)).Rec(),
            T("effects", "Desligar animações e efeitos visuais", "Janelas abrem na hora, sem animação nem sombra. Ajuda mais em PC fraco.",
                R("HKCU", CV + @"Explorer\VisualEffects", "VisualFXSetting", 2, 0),
                R("HKCU", @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1"),
                R("HKCU", @"Control Panel\Desktop", "UserPreferencesMask", new byte[] { 0x90, 0x12, 0x03, 0x80, 0x10, 0, 0, 0 }, new byte[] { 0x9E, 0x1E, 0x07, 0x80, 0x12, 0, 0, 0 })).Boot(),
            T("hibernate", "Desligar hibernação", "Libera vários GB no disco C:. O PC perde a opção Hibernar e a inicialização rápida.", new HibernateOp()),
            T("vbs", "Desligar isolamento de núcleo (VBS)", "Pode dar alguns FPS a mais, principalmente em processador antigo.",
                R("HKLM", Ctl + @"DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0, null),
                R("HKLM", Ctl + "DeviceGuard", "EnableVirtualizationBasedSecurity", 0, null)).Boot()
                .Warn("O isolamento de núcleo protege o Windows contra drivers maliciosos. Desligar deixa o PC menos seguro, e alguns jogos com anti-cheat podem exigir que ele esteja ligado."),
            T("hyperv", "Desligar o Hyper-V", "Remove a camada de virtualização do Windows.", new BcdOp("hypervisorlaunchtype", "off")).Boot()
                .Warn("WSL, Docker, Sandbox do Windows e alguns emuladores de Android param de funcionar enquanto isto estiver ligado."),
        };

        public static readonly List<Tweak> Privacy = new List<Tweak>
        {
            T("telemetry", "Reduzir telemetria", "Envia à Microsoft o mínimo que a sua edição do Windows permite.",
                R("HKLM", Pol + "DataCollection", "AllowTelemetry", 0, null), S("DiagTrack", "auto;running"),
                new TaskOp(@"Microsoft\Windows\Customer Experience Improvement Program\Consolidator")).Rec(),
            T("ads", "Tirar anúncios e sugestões", "Remove apps sugeridos no menu Iniciar, dicas e propaganda nas Configurações.",
                R("HKCU", CV + "ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0, 1),
                R("HKCU", CV + "ContentDeliveryManager", "SoftLandingEnabled", 0, 1),
                R("HKCU", CV + "ContentDeliveryManager", "SubscribedContent-338389Enabled", 0, 1),
                R("HKCU", CV + "ContentDeliveryManager", "SubscribedContent-338393Enabled", 0, 1),
                R("HKCU", CV + "ContentDeliveryManager", "SubscribedContent-353694Enabled", 0, 1),
                R("HKCU", CV + "ContentDeliveryManager", "SubscribedContent-353696Enabled", 0, 1)).Rec(),
            T("bing", "Tirar o Bing da pesquisa", "A pesquisa do menu Iniciar mostra só o que está no seu PC.",
                R("HKCU", CV + "Search", "BingSearchEnabled", 0, null)).Rec(),
            T("activity", "Não enviar histórico de atividades", "O Windows deixa de publicar o que você abriu e usou.",
                R("HKLM", Pol + "System", "PublishUserActivities", 0, null)).Rec(),
            T("cortana", "Desligar a Cortana", "Impede a assistente de rodar em segundo plano.",
                R("HKLM", Pol + "Windows Search", "AllowCortana", 0, null)).Rec(),
            T("copilot", "Desligar o Copilot", "Tira o botão da barra de tarefas e bloqueia o painel.",
                R("HKCU", CV + @"Explorer\Advanced", "ShowCopilotButton", 0, null),
                R("HKLM", Pol + "WindowsCopilot", "TurnOffWindowsCopilot", 1, null),
                R("HKCU", @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null)).Boot(),
            T("updates", "Atualizar só quando eu mandar", "O Windows Update continua funcionando, mas só quando você abre e clica em procurar.",
                R("HKLM", Pol + @"WindowsUpdate\AU", "NoAutoUpdate", 1, null))
                .Warn("As correções de segurança deixam de chegar sozinhas. Lembre de abrir o Windows Update pelo menos uma vez por mês."),
        };

        public static readonly List<Tweak> Services = new List<Tweak>
        {
            T("svc-unused", "Serviços que quase ninguém usa", "Modo demonstração de loja, Windows Insider, fax e registro remoto.",
                S("RetailDemo", "demand"), S("wisvc", "demand"), S("Fax", "demand"), S("RemoteRegistry", "disabled")).Rec(),
            T("svc-search", "Desligar indexação de arquivos", "Reduz o uso de disco. Pesquisar arquivos fica mais lento.", S("WSearch", "delayed-auto;running")),
            T("svc-xbox", "Desligar serviços do Xbox", "Só para quem não joga nada pelo app Xbox ou Game Pass.",
                S("XblAuthManager", "demand"), S("XblGameSave", "demand"), S("XboxNetApiSvc", "demand"), S("XboxGipSvc", "demand"))
                .Warn("Game Pass, Minecraft da loja, saves na nuvem e alguns acessórios de controle Xbox deixam de funcionar."),
            T("svc-print", "Desligar impressão", "Só para quem não usa impressora nem salva em PDF.", S("Spooler", "auto;running"))
                .Warn("Impressoras e a opção Imprimir em PDF param de funcionar."),
            T("svc-bt", "Desligar Bluetooth", "Só para quem não usa nenhum aparelho Bluetooth.", S("bthserv", "demand"))
                .Warn("Fone, controle, mouse e teclado Bluetooth param de funcionar."),
            T("svc-bio", "Desligar biometria", "Impressão digital e reconhecimento facial.", S("WbioSrvc", "demand"))
                .Warn("Você não vai conseguir entrar no Windows com digital ou rosto. Tenha certeza de que sabe seu PIN ou senha."),
            T("svc-rdp", "Desligar área de trabalho remota", "Impede o acesso a este PC pela rede.", S("TermService", "demand"), S("SessionEnv", "demand"))
                .Warn("Ninguém, nem você, vai conseguir acessar este PC pela Área de Trabalho Remota."),
        };

        // Scripts do pacote que têm efeito, mas costumam atrapalhar mais do que ajudar. Sempre com aviso e desfazer.
        public static readonly List<Tweak> Broken = new List<Tweak>
        {
            T("bad-services", "Desativar serviços do sistema", "Diagnóstico, relógio, compatibilidade, teclado de toque e otimização de entrega.",
                S("DPS", "auto;running"), S("W32Time", "demand"), S("PcaSvc", "auto;running"), S("TabletInputService", "demand"), S("DoSvc", "delayed-auto"))
                .Bad("Desliga coisas úteis. O relógio pode atrasar e quebrar logins e jogos online, o solucionador de problemas para, e digitar na pesquisa ou em apps da loja pode falhar."),
            T("bad-prefetch", "Desabilitar Prefetch e Superfetch", "O Windows deixa de preparar na memória os programas que você mais abre.",
                R("HKLM", Ctl + @"Session Manager\Memory Management\PrefetchParameters", "EnablePrefetcher", 0, 3),
                R("HKLM", Ctl + @"Session Manager\Memory Management\PrefetchParameters", "EnableSuperfetch", 0, 3)).Boot()
                .Bad("Costuma deixar a abertura de programas mais lenta."),
            T("bad-timer", "Ajuste de timer da Intel", "Muda como o Windows conta o tempo do processador.",
                new BcdOp("useplatformtick", "yes"), new BcdOp("disabledynamictick", "yes"), new BcdOp("tscsyncpolicy", "enhanced")).Boot()
                .Bad("Em muitos PCs piora o desempenho: pode causar travadinhas, som falhando e mais consumo de energia. Se notar isso, desligue e reinicie."),
            T("bad-smartscreen", "Desabilitar SmartScreen", "Desliga o aviso que aparece ao abrir programas baixados.",
                R("HKLM", CV + "Explorer", "SmartScreenEnabled", "Off", null))
                .Bad("O Windows deixa de avisar sobre programas perigosos baixados da internet. Não dá nenhum FPS."),
        };

        public static readonly List<string> Gpus = GpuKeys().Select(k => k.Value.GetValue("DriverDesc") as string)
            .Where(d => d != null && !d.StartsWith("Microsoft")).Distinct().ToList();
        public static readonly List<Tweak> Gpu = BuildGpu();

        static IEnumerable<KeyValuePair<string, RegistryKey>> GpuKeys()
        {
            using (var c = Registry.LocalMachine.OpenSubKey(GpuClass))
            {
                if (c == null) yield break;
                foreach (string n in c.GetSubKeyNames().Where(x => x.Length == 4 && x.All(char.IsDigit)))
                    using (var k = c.OpenSubKey(n)) if (k != null) yield return new KeyValuePair<string, RegistryKey>(GpuClass + "\\" + n, k);
            }
        }

        static List<Tweak> BuildGpu()
        {
            var l = new List<Tweak>
            {
                T("mpo", "Desligar MPO", "Resolve tela piscando, travadinhas e tela preta em quem usa dois monitores. Sem esses problemas, deixe como está.",
                    R("HKLM", @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5, null)).Boot(),
                T("hags", "Desligar agendamento por hardware (HAGS)", "Pode reduzir travadinhas em placas antigas. Não use com DLSS Frame Generation, que precisa dele.",
                    R("HKLM", Ctl + "GraphicsDrivers", "HwSchMode", 1, null)).Boot(),
            };
            // O ULPS fica na chave do adaptador.
            var ulps = GpuKeys().Where(k => k.Value.GetValue("EnableUlps") is int).Select(k => R("HKLM", k.Key, "EnableUlps", 0, 1)).ToArray();
            if (ulps.Length > 0) l.Add(T("ulps", "Desligar ULPS (AMD)", "Impede a placa AMD de entrar em economia profunda, que causa quedas de clock.", ulps).Boot());
            l.Add(T("amdcrash", "Desligar AMD Crash Defender", "Serviço da AMD que monitora travamentos do driver.", S("AMD Crash Defender Service", "auto;running")));
            l.Add(T("nvtel", "Desligar telemetria da NVIDIA", "Serviço que envia dados de uso, presente em drivers antigos.", S("NvTelemetryContainer", "auto;running")));
            return l;
        }

        public static Tweak GameTweak(string name, string[] exes) { return T("game-" + name, name, "", exes.Select(Prio).ToArray()); }

        static StoreApp A(string name, string package, string note = "") { return new StoreApp { Name = name, Package = package, Note = note }; }

        public static readonly List<StoreApp> Apps = new List<StoreApp>
        {
            A("3D Builder", "Microsoft.3DBuilder"),
            A("Alarmes e Relógio", "Microsoft.WindowsAlarms"),
            A("Assistência Rápida", "MicrosoftCorporationII.QuickAssist"),
            A("Calculadora", "Microsoft.WindowsCalculator"),
            A("Câmera", "Microsoft.WindowsCamera"),
            A("Clima", "Microsoft.BingWeather"),
            A("Copilot", "Microsoft.Copilot"),
            A("Cortana", "Microsoft.549981C3F5F10"),
            A("Dicas", "Microsoft.Getstarted"),
            A("Email e Calendário", "microsoft.windowscommunicationsapps"),
            A("Filmes e TV", "Microsoft.ZuneVideo"),
            A("Fotos", "Microsoft.Windows.Photos", "É o visualizador de imagens padrão."),
            A("Groove Música", "Microsoft.ZuneMusic"),
            A("Hub de Comentários", "Microsoft.WindowsFeedbackHub"),
            A("LinkedIn", "7EE7776C.LinkedInforWindows"),
            A("Mapas", "Microsoft.WindowsMaps"),
            A("Mensagens", "Microsoft.Messaging"),
            new StoreApp { Name = "Microsoft Store", Package = "Microsoft.WindowsStore", Note = "", Warn = "Sem ela você não instala nem atualiza apps da loja, e não consegue trazer de volta os outros apps removidos aqui. Para tentar recuperar a loja, abra o Prompt de Comando e use: wsreset -i" },
            A("Notícias", "Microsoft.BingNews"),
            A("Office (atalho)", "Microsoft.MicrosoftOfficeHub", "Não remove o Word nem o Excel."),
            A("Outlook novo", "Microsoft.OutlookForWindows"),
            A("Pessoas", "Microsoft.People"),
            A("Solitaire", "Microsoft.MicrosoftSolitaireCollection"),
            A("Vincular ao Celular", "Microsoft.YourPhone"),
            A("WhatsApp", "5319275A.WhatsAppDesktop"),
            A("Xbox", "Microsoft.GamingApp", "Necessário para o Game Pass."),
            A("Xbox Console Companion", "Microsoft.XboxApp"),
            A("Xbox Game Bar", "Microsoft.XboxGamingOverlay", "Painel do Win+G."),
        };

        static string Local(string p) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), p); }
        static string Win(string p) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), p); }

        public static readonly List<CleanTarget> Clean = new List<CleanTarget>
        {
            new CleanTarget { Title = "Arquivos temporários", Text = "Sobras de programas com mais de um dia.", Default = true, MinHours = 24, Dirs = new[] { Local("Temp"), Win("Temp") } },
            new CleanTarget { Title = "Downloads do Windows Update", Text = "O Windows baixa de novo se precisar.", Default = true, IsUpdate = true, Dirs = new[] { Win(@"SoftwareDistribution\Download") } },
            new CleanTarget { Title = "Cache de shaders", Text = "Ajuda com erros gráficos. Os jogos podem engasgar na primeira abertura.", Dirs = new[] { Local(@"NVIDIA\DXCache"), Local(@"NVIDIA\GLCache"), Local(@"AMD\DxCache"), Local("D3DSCache") } },
            new CleanTarget { Title = "Lixeira", Text = "Apaga de vez tudo o que está nela.", IsBin = true },
        };

        public static IEnumerable<Tweak> All(IEnumerable<Game> games)
        {
            return Performance.Concat(Privacy).Concat(Services).Concat(Gpu).Concat(Broken).Concat(games.Select(g => g.Tweak));
        }
    }
}
