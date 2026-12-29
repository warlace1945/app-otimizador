using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WindowsBoost
{
    // Find diz como reconhecer o jogo instalado, separado por "|":
    // número = código na Steam, %PASTA% = pasta que existe, texto = nome em Programas instalados (com * no fim, basta começar igual).
    class Game { public string Name, Find; public string[] Exes; public bool Custom, Installed; public Tweak Tweak; }

    static class GameList
    {
        static Game G(string name, string find, params string[] exes)
        {
            return new Game { Name = name, Find = find, Exes = exes, Tweak = Catalog.GameTweak(name, exes) };
        }

        static List<Game> Known()
        {
            return new List<Game>
            {
                G("Among Us", "945360", "Among Us.exe"),
                G("Apex Legends", "1172470", "r5apex.exe", "r5apex_dx12.exe"),
                G("ARK: Survival Ascended", "2399830", "ArkAscended.exe"),
                G("ARK: Survival Evolved", "346110", "ShooterGame.exe"),
                G("Baldur's Gate 3", "1086940", "bg3.exe", "bg3_dx11.exe"),
                G("Battlefield", "1238840|1238810|1517290|2807960|Battlefield 1|Battlefield V|Battlefield 4|Battlefield 2042|Battlefield 6", "bf3.exe", "bf4.exe", "bfh.exe", "bf1.exe", "bfv.exe", "bf2042.exe", "bf6.exe"),
                G("Black Myth: Wukong", "2358720", "b1-Win64-Shipping.exe"),
                G("COD Black Ops", "42700|202970|311210|Call of Duty Black Ops*", "BlackOps.exe", "t6mp.exe", "t6zm.exe", "t6sp.exe", "BlackOps3.exe", "BlackOps4.exe", "BlackOpsColdWar.exe"),
                G("COD Warzone", "1938090|1962663|Call of Duty", "cod.exe"),
                G("Counter-Strike 2", "730", "cs2.exe"),
                G("Cyberpunk 2077", "1091500", "Cyberpunk2077.exe"),
                G("DayZ", "221100", "DayZ_x64.exe"),
                G("Dead by Daylight", "381210", "DeadByDaylight-Win64-Shipping.exe", "DeadByDaylight-EGS-Shipping.exe", "DeadByDaylight-WinGDK-Shipping.exe"),
                G("Dota 2", "570", "dota2.exe"),
                G("EA Sports FC", "2195250|2669320|3405690|EA SPORTS FC*", "FC24.exe", "FC25.exe", "FC26.exe"),
                G("eFootball", "1665460", "eFootball.exe"),
                G("Elden Ring", "1245620", "eldenring.exe"),
                G("Escape from Tarkov", "Battlestate Games Escape from Tarkov", "EscapeFromTarkov.exe"),
                G("Euro Truck Simulator 2", "227300", "eurotrucks2.exe"),
                G("Fall Guys", "1097150", "FallGuys_client_game.exe"),
                G("FiveM", @"%LOCALAPPDATA%\FiveM", "FiveM_GTAProcess.exe", "FiveM_b2372_GTAProcess.exe", "FiveM_b2699_GTAProcess.exe", "FiveM_b2802_GTAProcess.exe", "FiveM_b2944_GTAProcess.exe", "FiveM_b3095_GTAProcess.exe", "FiveM_b3258_GTAProcess.exe"),
                G("Fortnite", "Fortnite", "FortniteClient-Win64-Shipping.exe"),
                G("Forza Horizon 5", "1551360", "ForzaHorizon5.exe"),
                G("Friday the 13th", "438740", "SummerCamp.exe"),
                G("Garry's Mod", "4000", "gmod.exe"),
                G("Genshin Impact", "Genshin Impact", "GenshinImpact.exe"),
                G("God of War", "1593500", "GoW.exe"),
                G("GTA V", "271590|3240220|Grand Theft Auto V*", "GTA5.exe", "GTA5_Enhanced.exe"),
                G("Helldivers 2", "553850", "helldivers2.exe"),
                G("Hogwarts Legacy", "990080", "HogwartsLegacy.exe"),
                G("League of Legends", "League of Legends*", "League of Legends.exe"),
                G("Left 4 Dead 2", "550", "left4dead2.exe"),
                G("Lethal Company", "1966720", "Lethal Company.exe"),
                G("Marvel Rivals", "2767030", "Marvel-Win64-Shipping.exe"),
                G("Minecraft", @"%APPDATA%\.minecraft\versions|Minecraft Launcher", "javaw.exe", "Minecraft.Windows.exe"),
                G("Overwatch 2", "2357570|Overwatch", "Overwatch.exe"),
                G("Palworld", "1623730", "Palworld-Win64-Shipping.exe"),
                G("Phasmophobia", "739630", "Phasmophobia.exe"),
                G("Project Zomboid", "108600", "ProjectZomboid64.exe"),
                G("PUBG", "578080|PUBG BATTLEGROUNDS", "TslGame.exe"),
                G("Rainbow Six Siege", "359550|Tom Clancy's Rainbow Six Siege*", "RainbowSix.exe", "RainbowSix_Vulkan.exe", "RainbowSix_DX11.exe"),
                G("Red Dead Redemption 2", "1174180", "RDR2.exe"),
                G("Resident Evil 4", "2050650", "re4.exe"),
                G("Roblox", @"Roblox Player*|%LOCALAPPDATA%\Roblox\Versions", "RobloxPlayerBeta.exe"),
                G("Rocket League", "252950", "RocketLeague.exe"),
                G("Rust", "252490", "RustClient.exe"),
                G("Sea of Thieves", "1172620", "SoTGame.exe"),
                G("Sons of the Forest", "1326470", "SonsOfTheForest.exe"),
                G("Stardew Valley", "413150", "Stardew Valley.exe"),
                G("Terraria", "105600", "Terraria.exe"),
                G("The Forest", "242760", "TheForest.exe"),
                G("The Outlast Trials", "1304930", "TOTClient-Win64-Shipping.exe"),
                G("The Sims 4", "1222670", "TS4_x64.exe"),
                G("The Witcher 3", "292030|The Witcher 3*", "witcher3.exe"),
                G("Valorant", "VALORANT", "VALORANT-Win64-Shipping.exe"),
            };
        }

        public static string File { get { return Path.Combine(Sys.DataDir, "jogos.txt"); } }

        // Só nomes simples de .exe: o nome vira parte de uma chave do registro.
        public static bool ValidExe(string s) { return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && s.IndexOfAny(Path.GetInvalidFileNameChars()) < 0; }

        public static List<Game> Load()
        {
            var l = Known();
            if (System.IO.File.Exists(File))
                foreach (string exe in System.IO.File.ReadAllLines(File).Where(ValidExe).Distinct(StringComparer.OrdinalIgnoreCase))
                    if (!l.Any(g => g.Exes.Contains(exe, StringComparer.OrdinalIgnoreCase)))
                    { var g = G(Path.GetFileNameWithoutExtension(exe), "", exe); g.Custom = true; l.Add(g); }
            return l;
        }

        static string Plain(string s) { return new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant(); }

        // Marca os jogos instalados olhando a Steam, a Epic e a lista de programas do Windows. Só lê.
        public static void Detect(List<Game> games)
        {
            var steam = new HashSet<string>(); var titles = new HashSet<string>();
            Quiet(() => ReadPrograms(RegistryHive.LocalMachine, RegistryView.Registry64, steam, titles));
            Quiet(() => ReadPrograms(RegistryHive.LocalMachine, RegistryView.Registry32, steam, titles));
            Quiet(() => ReadPrograms(RegistryHive.CurrentUser, RegistryView.Registry64, steam, titles));
            Quiet(() => ReadSteam(steam));
            Quiet(() =>
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
                if (!Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir, "*.item"))
                {
                    var m = Regex.Match(System.IO.File.ReadAllText(f), "\"DisplayName\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) titles.Add(Plain(m.Groups[1].Value));
                }
            });
            foreach (var g in games) g.Installed = g.Custom || titles.Contains(Plain(g.Name)) || g.Find.Split('|').Any(f => Matches(f, steam, titles));
        }

        static bool Matches(string f, HashSet<string> steam, HashSet<string> titles)
        {
            if (f == "") return false;
            if (f.All(char.IsDigit)) return steam.Contains(f);
            if (f[0] == '%') return Directory.Exists(Environment.ExpandEnvironmentVariables(f));
            string p = Plain(f);
            return f.EndsWith("*") ? titles.Any(t => t.StartsWith(p, StringComparison.Ordinal)) : titles.Contains(p);
        }

        static void ReadPrograms(RegistryHive hive, RegistryView view, HashSet<string> steam, HashSet<string> titles)
        {
            using (var b = RegistryKey.OpenBaseKey(hive, view)) using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
            {
                if (k == null) return;
                foreach (string n in k.GetSubKeyNames())
                {
                    if (n.StartsWith("Steam App ")) steam.Add(n.Substring(10));
                    using (var s = k.OpenSubKey(n)) { var d = s == null ? null : s.GetValue("DisplayName") as string; if (d != null) titles.Add(Plain(d)); }
                }
            }
        }

        static void ReadSteam(HashSet<string> steam)
        {
            string root;
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")) root = k == null ? null : k.GetValue("SteamPath") as string;
            if (root == null) return;
            var libs = new List<string> { root };
            string vdf = Path.Combine(root, @"steamapps\libraryfolders.vdf");
            if (System.IO.File.Exists(vdf))
                foreach (Match m in Regex.Matches(System.IO.File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            foreach (string dir in libs.Select(l => Path.Combine(l, "steamapps")).Where(Directory.Exists))
                foreach (string f in Directory.GetFiles(dir, "appmanifest_*.acf")) steam.Add(Path.GetFileNameWithoutExtension(f).Substring(12));
        }

        static void Quiet(Action a)
        {
            try { a(); } catch (Exception e) { Sys.Log("Busca de jogos: " + e.Message); }
        }
    }
}
