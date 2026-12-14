// Emplacements et réglages locaux, communs aux outils d'export et au serveur.
//   Projet : le dossier de la carte (celui qui contient site\ et tools\), retrouvé depuis l'exécutable.
//   Jeu    : le dossier du jeu, celui qui contient romfs\romfs.bin, romfs\index.json et totk.exe. Par ordre de priorité :
//            variable d'environnement TOTK_JEU, ligne « jeu=… » de local.ini, sinon le dossier qui contient la carte
//            (disposition d'origine : <jeu>\carte-3d\).
//   Work   : <Projet>\work, le cache (index du romfs réduit, poses des grottes, copies de sauvegardes).
//   Ecritures : « ecritures=oui » dans local.ini autorise la carte à écrire dans le jeu (tampons, balises, téléportation,
//            tampons écrits dans la sauvegarde). Coupé par défaut ; la lecture (suivi de Link, entités, progression) reste.
//   Data   : les données de la carte, fabriquées depuis le jeu : <Projet>\site\data, ou <racine>\donnees une fois installé,
//            ou le dossier de la ligne « donnees=… » de local.ini.
// local.ini se trouve dans <Projet> (dans <racine> une fois installé, voir plus bas), n'est pas publié, et ne contient que des lignes « clé=valeur » (# : commentaire).
using System;
using System.IO;
using System.Collections.Generic;

public static class Chemins {
    public static readonly string Projet, Racine, Work, Data;
    public static readonly bool Installe;
    public static string Jeu;      // peut être changé par le lanceur quand l'utilisateur choisit le dossier
    public static readonly bool Ecritures;
    // Langue des textes du lanceur et des outils : « interface=fr » ou « interface=en » dans local.ini, sinon celle de
    // Windows (français si Windows est en français, anglais pour toute autre langue).
    public static readonly bool Anglais;
    public static string T(string fr, string en) { return Anglais ? en : fr; }
    // Langue des textes tirés du jeu : « langue= » dans local.ini, sinon EUfr en français et USen en anglais.
    public static string LangueJeu() { return Reglage("langue", Anglais ? "USen" : "EUfr"); }
    static readonly Dictionary<string, string> local = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    static Chemins() {
        string d = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        Projet = d;
        for (string p = d; p != null; p = Path.GetDirectoryName(p))
            if (Directory.Exists(Path.Combine(p, "site")) && Directory.Exists(Path.Combine(p, "tools"))) { Projet = p; break; }
        Projet = Projet.TrimEnd('\\');
        // Installé par l'installateur (Velopack) : le programme est dans <racine>\current\, que chaque mise à jour remplace
        // en entier. Réglages (local.ini), cache (work\) et données (donnees\) vivent donc un cran plus haut, dans <racine> :
        // gardés aux mises à jour, effacés à la désinstallation. Sinon (dépôt cloné, zip) : tout reste dans le dossier de la carte.
        string haut = Path.GetDirectoryName(Projet);
        Installe = haut != null && string.Equals(Path.GetFileName(Projet), "current", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(haut, "Update.exe"));
        Racine = Installe ? haut : Projet;
        string ini = Path.Combine(Racine, "local.ini");
        if (File.Exists(ini)) foreach (string line in File.ReadAllLines(ini)) {
            string t = line.Trim(); int eq = t.IndexOf('=');
            if (t.Length == 0 || t[0] == '#' || t[0] == ';' || eq < 1) continue;
            local[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim().Trim('"');
        }
        string jeu = Environment.GetEnvironmentVariable("TOTK_JEU");
        if (string.IsNullOrEmpty(jeu)) jeu = Reglage("jeu", null);
        if (string.IsNullOrEmpty(jeu)) jeu = Installe ? Racine : Path.GetDirectoryName(Projet);      // installé : jeu inconnu, le lanceur le demande
        Jeu = Path.GetFullPath(jeu).TrimEnd('\\');
        Work = Path.Combine(Racine, "work");
        string don = Reglage("donnees", null);      // « donnees=D:\… » dans local.ini : les données de la carte ailleurs (autre disque)
        Data = Path.GetFullPath(!string.IsNullOrEmpty(don) ? don : Installe ? Path.Combine(Racine, "donnees") : Path.Combine(Projet, @"site\data")).TrimEnd('\\');
        string itf = Reglage("interface", "").ToLowerInvariant();
        Anglais = itf.StartsWith("en") || (!itf.StartsWith("fr") && System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "fr");
        string e = Reglage("ecritures", "non").ToLowerInvariant();
        Ecritures = e == "oui" || e == "1" || e == "true" || e == "yes";
    }

    public static string Reglage(string cle, string defaut) { string v; return local.TryGetValue(cle, out v) && v.Length > 0 ? v : defaut; }

    // Écrit « cle=valeur » dans local.ini (remplace la ligne de cette clé, garde les autres).
    public static void EcrireReglage(string cle, string valeur) {
        string ini = Path.Combine(Racine, "local.ini");
        var lignes = new List<string>(File.Exists(ini) ? File.ReadAllLines(ini) : new string[0]); bool fait = false;
        for (int i = 0; i < lignes.Count; i++) {
            string t = lignes[i].Trim(); int eq = t.IndexOf('=');
            if (eq > 0 && string.Equals(t.Substring(0, eq).Trim(), cle, StringComparison.OrdinalIgnoreCase)) { lignes[i] = cle + "=" + valeur; fait = true; }
        }
        if (!fait) lignes.Add(cle + "=" + valeur);
        File.WriteAllLines(ini, lignes.ToArray()); local[cle] = valeur;
    }

    // Le dossier contient-il le jeu (romfs\romfs.bin et romfs\index.json) ?
    public static bool EstLeJeu(string d) { return d != null && File.Exists(Path.Combine(d, @"romfs\romfs.bin")) && File.Exists(Path.Combine(d, @"romfs\index.json")); }

    // Dossier de libzstd.dll (1.5.x), ou null : variable TOTK_ZSTD, tools\, Git for Windows (registre, git.exe du PATH, Program Files).
    public static string Zstd() {
        var dirs = new List<string>();
        string env = Environment.GetEnvironmentVariable("TOTK_ZSTD"); if (!string.IsNullOrEmpty(env)) dirs.Add(env);
        dirs.Add(Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
        dirs.Add(Path.Combine(Projet, "tools"));
        foreach (Microsoft.Win32.RegistryKey hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
            try { using (var k = hive.OpenSubKey(@"SOFTWARE\GitForWindows")) { string ip = k == null ? null : k.GetValue("InstallPath") as string; if (ip != null) dirs.Add(Path.Combine(ip, @"mingw64\bin")); } } catch (Exception) { }
        foreach (string p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            try { if (p.Length > 0 && File.Exists(Path.Combine(p, "git.exe"))) dirs.Add(Path.GetFullPath(Path.Combine(p, @"..\mingw64\bin"))); } catch (Exception) { }
        foreach (string pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("LOCALAPPDATA") + @"\Programs" })
            if (!string.IsNullOrEmpty(pf)) dirs.Add(Path.Combine(pf, @"Git\mingw64\bin"));
        foreach (string d in dirs) try { if (File.Exists(Path.Combine(d, "libzstd.dll"))) return d; } catch (Exception) { }
        return null;
    }

    // Arrête l'outil avec un message clair si le jeu n'est pas là où on le cherche.
    public static void VerifierJeu() {
        if (EstLeJeu(Jeu)) return;
        if (Anglais) {
            Console.Error.WriteLine("Game not found: " + Jeu + @"\romfs\romfs.bin and romfs\index.json are missing.");
            Console.Error.WriteLine("Give the game folder (the one with romfs\\ and totk.exe): a line \"jeu=C:\\...\\game folder\"");
            Console.Error.WriteLine("in " + Path.Combine(Racine, "local.ini") + ", or the TOTK_JEU environment variable.");
            Environment.Exit(2);
        }
        Console.Error.WriteLine("Jeu introuvable : " + Jeu + @"\romfs\romfs.bin et romfs\index.json manquent.");
        Console.Error.WriteLine("Indique le dossier du jeu (celui qui contient romfs\\ et totk.exe) : ligne « jeu=C:\\…\\dossier du jeu »");
        Console.Error.WriteLine("dans " + Path.Combine(Racine, "local.ini") + ", ou variable d'environnement TOTK_JEU.");
        Environment.Exit(2);
    }
}
