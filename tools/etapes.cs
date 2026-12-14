// Fabrication des données de la carte : lit tools\etapes.txt (seule liste des étapes et de leur ordre) et lance les outils.
// Partagé par fabriquer.exe (console, appelé par fabriquer.cmd) et par le lanceur (fenêtre, lanceur.cs).
//   fabriquer.exe [dossier des données] [langue] [tout]
//     dossier : site\data par défaut ; langue : « langue= » de local.ini, sinon EUfr ; tout : refait aussi les étapes faites.
// Un groupe d'étapes fini laisse un témoin dans <données>\.etapes\<groupe>.fait, qui contient ses commandes : il n'est pas
// refait tant qu'elles ne changent pas. Journal complet : work\fabrication.log.
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;

public class Etape { public string Groupe, Libelle, Commande; }

public class Fabrique {
    public readonly string Donnees, Langue, Outils, Work, Journal;
    public readonly List<Etape> Liste = new List<Etape>();
    public Action<int, int, string> Avance;      // étapes passées, total, libellé de l'étape en cours
    public Action<string> Ligne;                 // sortie des outils, ligne par ligne
    public volatile bool Annule;
    public string Erreur;                        // dernière erreur, lisible
    Process courant;
    readonly Queue<string> fin = new Queue<string>();

    public Fabrique(string donnees, string langue) {
        Donnees = Path.GetFullPath(donnees).TrimEnd('\\'); Langue = langue;
        Outils = Path.Combine(Chemins.Projet, "tools"); Work = Chemins.Work;
        Journal = Path.Combine(Work, "fabrication.log");
        string f = Path.Combine(Outils, "etapes.txt");
        foreach (string l in File.ReadAllLines(f, Encoding.UTF8)) {
            string t = l.Trim(); if (t.Length == 0 || t[0] == '#') continue;
            string[] p = t.Split(new[] { '|' }, 3); if (p.Length < 3) continue;
            string[] lb = p[1].Split('~');      // libellé « français ~ anglais »
            Liste.Add(new Etape { Groupe = p[0].Trim(), Libelle = (Chemins.Anglais && lb.Length > 1 ? lb[1] : lb[0]).Trim(),
                Commande = p[2].Trim().Replace("%D%", Donnees).Replace("%L%", Langue).Replace("%W%", Work) });
        }
    }

    // groupes dans l'ordre de la liste (lignes consécutives du même groupe)
    public List<List<Etape>> Groupes() {
        var g = new List<List<Etape>>();
        foreach (Etape e in Liste) { if (g.Count == 0 || g[g.Count - 1][0].Groupe != e.Groupe) g.Add(new List<Etape>()); g[g.Count - 1].Add(e); }
        return g;
    }
    string Temoin(List<Etape> g) { return Path.Combine(Donnees, ".etapes", g[0].Groupe + ".fait"); }
    static string Signature(List<Etape> g) { var s = new StringBuilder(); foreach (Etape e in g) s.Append(e.Commande).Append('\n'); return s.ToString(); }
    public bool Faite(List<Etape> g) { string t = Temoin(g); return File.Exists(t) && File.ReadAllText(t, Encoding.UTF8) == Signature(g); }
    public bool ToutFait() { foreach (var g in Groupes()) if (!Faite(g)) return false; return true; }
    // données faites avant les témoins (fabriquer.cmd d'avant le 2026-12-14) : présentes, mais sans aucun témoin
    public bool DonneesAnciennes() { return !Directory.Exists(Path.Combine(Donnees, ".etapes")) && File.Exists(Path.Combine(Donnees, @"surface\manifest.json")); }

    void Log(string s) {
        lock (fin) { fin.Enqueue(s); while (fin.Count > 12) fin.Dequeue(); }
        try { File.AppendAllText(Journal, s + "\r\n", Encoding.UTF8); } catch (Exception) { }
        if (Ligne != null) Ligne(s);
    }
    public string DernieresLignes() { lock (fin) return string.Join("\n", fin.ToArray()); }
    public void Arreter() { Annule = true; try { if (courant != null && !courant.HasExited) courant.Kill(); } catch (Exception) { } }

    // Fait les groupes qui manquent (tous si « tout »). Rend vrai si tout est fait ; sinon Erreur dit pourquoi.
    public bool Executer(bool tout) {
        Directory.CreateDirectory(Work); Directory.CreateDirectory(Donnees); Directory.CreateDirectory(Path.Combine(Donnees, ".etapes"));
        Log("");
        Log("==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " : données vers " + Donnees + Chemins.T(" (langue ", " (language ") + Langue + "), jeu : " + Chemins.Jeu);
        int n = 0, total = Liste.Count;
        foreach (var g in Groupes()) {
            if (!tout && Faite(g)) { n += g.Count; if (Avance != null) Avance(n, total, g[g.Count - 1].Libelle + Chemins.T(" (déjà faite)", " (already done)")); continue; }
            string t = Temoin(g); if (File.Exists(t)) File.Delete(t);
            foreach (Etape e in g) {
                if (Annule) { Erreur = Chemins.T("Fabrication arrêtée.", "Build stopped."); return false; }
                if (Avance != null) Avance(n, total, e.Libelle);
                Log("== " + e.Libelle + "   [" + DateTime.Now.ToString("HH:mm:ss") + "]   " + e.Commande);
                string err = Lancer(e);
                if (err != null) { Erreur = Chemins.T("L'étape « ", "Step \"") + e.Libelle + Chemins.T(" » n'a pas abouti : ", "\" failed: ") + err; Log("ÉCHEC : " + Erreur); return false; }
                n++;
            }
            File.WriteAllText(t, Signature(g), Encoding.UTF8);
        }
        if (Avance != null) Avance(total, total, Chemins.T("Terminé", "Done"));
        Log("==== terminé " + DateTime.Now.ToString("HH:mm:ss"));
        return true;
    }

    // une étape : action (!effacer, !dossier) ou outil de tools\ ; rend null si elle a abouti, sinon la raison
    string Lancer(Etape e) {
        string c = e.Commande; int sp = c.IndexOf(' ');
        string tete = sp < 0 ? c : c.Substring(0, sp), reste = sp < 0 ? "" : c.Substring(sp + 1).Trim();
        try {
            if (tete == "!effacer" || tete == "!dossier") {
                string p = Path.GetFullPath(reste.Trim('"'));
                // garde-fou : on n'efface et ne crée que sous le dossier des données ou work
                if (!p.StartsWith(Donnees + "\\", StringComparison.OrdinalIgnoreCase) && !p.StartsWith(Work + "\\", StringComparison.OrdinalIgnoreCase))
                    return Chemins.T("chemin hors des données et de work : ", "path outside the data and work folders: ") + p;
                if (tete == "!dossier") Directory.CreateDirectory(p);
                else if (Directory.Exists(p)) Directory.Delete(p, true);
                else if (File.Exists(p)) File.Delete(p);
                return null;
            }
            string exe = Path.Combine(Outils, tete);
            if (!File.Exists(exe)) return Chemins.T("outil absent : ", "missing tool: ") + exe + Chemins.T(" (compiler avec tools\\construire.cmd)", " (build it with tools\\construire.cmd)");
            var si = new ProcessStartInfo(exe, reste) { WorkingDirectory = Work, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true };
            Encoding oem = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            si.StandardOutputEncoding = oem; si.StandardErrorEncoding = oem;
            using (Process p = new Process { StartInfo = si }) {
                p.OutputDataReceived += (s, a) => { if (a.Data != null) Log("   " + a.Data); };
                p.ErrorDataReceived += (s, a) => { if (a.Data != null) Log("   " + a.Data); };
                courant = p; p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); p.WaitForExit(); courant = null;
                if (Annule) return Chemins.T("arrêtée", "stopped");
                if (p.ExitCode == 0) return null;
                return p.ExitCode == 2 ? Chemins.T("jeu introuvable (voir le journal)", "game not found (see the log)") : p.ExitCode == 3 ? Chemins.T("libzstd.dll introuvable (installe Git for Windows)", "libzstd.dll not found (install Git for Windows)") : Chemins.T("code de sortie ", "exit code ") + p.ExitCode;
            }
        } catch (Exception x) { return x.Message; }
    }
}

// fabriquer.exe : la même fabrication, dans la console (fabriquer.cmd)
public static class Fabriquer {
    public static int Main(string[] a) {
        bool tout = false; var args = new List<string>();
        foreach (string s in a) if (s.Equals("tout", StringComparison.OrdinalIgnoreCase)) tout = true; else args.Add(s);
        string d = args.Count > 0 ? args[0] : Chemins.Data;
        string l = args.Count > 1 ? args[1] : Chemins.LangueJeu();
        if (!Chemins.EstLeJeu(Chemins.Jeu)) { Chemins.VerifierJeu(); return 2; }
        if (Chemins.Zstd() == null) {
            Console.WriteLine(Chemins.T("libzstd.dll introuvable : installe Git for Windows (https://git-scm.com/download/win), ou copie une libzstd.dll 64 bits dans tools\\.", "libzstd.dll not found: install Git for Windows (https://git-scm.com/download/win), or copy a 64-bit libzstd.dll into tools\\."));
            return 3;
        }
        var f = new Fabrique(d, l);
        int last = -1;
        f.Avance = (n, total, lib) => { if (n != last || lib == Chemins.T("Terminé", "Done")) { last = n; Console.WriteLine("[" + n + "/" + total + "] " + lib); } };
        f.Ligne = s => { if (s.StartsWith("   ")) Console.WriteLine(s); };
        Console.WriteLine(Chemins.T("Données vers ", "Data to ") + f.Donnees + Chemins.T(" (langue ", " (language ") + l + Chemins.T("), journal : ", "), log: ") + f.Journal);
        if (f.Executer(tout)) { Console.WriteLine(Chemins.T("Terminé : ", "Done: ") + f.Donnees); return 0; }
        Console.WriteLine();
        Console.WriteLine(Chemins.T("ÉCHEC — ", "FAILED — ") + f.Erreur);
        Console.WriteLine(Chemins.T("Journal complet : ", "Full log: ") + f.Journal + Chemins.T(". Corrige la cause puis relance : les étapes faites seront sautées.", ". Fix the cause and run again: finished steps will be skipped."));
        return 1;
    }
}
