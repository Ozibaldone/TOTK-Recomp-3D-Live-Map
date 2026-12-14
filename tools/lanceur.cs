// Lanceur de la carte (« Carte 3D.exe », à double-cliquer) : trouve le dossier du jeu (ou le demande et le note dans
// local.ini), vérifie libzstd, fabrique les données qui manquent (tools\etapes.txt, avec une barre d'avancement), puis
// démarre le serveur et ouvre la carte dans le navigateur. Fermer la fenêtre arrête le serveur.
//   Carte 3D.exe [--port N]      (port : « port= » de local.ini, sinon 8137)
// Les écritures dans le jeu restent coupées tant que local.ini ne dit pas « ecritures=oui » (voir chemins.cs).
// Deux fabrications du même fichier :
//   construire.cmd (csc, sans rien installer) : le lanceur seul, pour un dépôt cloné ;
//   installateur.cmd (dotnet + Velopack, symbole VELOPACK) : le lanceur de la carte installée par Setup.exe, qui cherche
//   en plus les mises à jour dans les publications GitHub du dépôt DEPOT (ou « depot= » de local.ini) et propose de les installer.
using System;
using System.IO;
using System.Net;
using System.Drawing;
using System.Threading;
using System.Diagnostics;
using System.Windows.Forms;
#if VELOPACK
using Velopack;
using Velopack.Sources;
#endif

public class Lanceur : Form {
    readonly Label titre = new Label(), statut = new Label(), etape = new Label();
    readonly ProgressBar barre = new ProgressBar();
    readonly TextBox sortie = new TextBox();
    readonly Button b1 = new Button(), b2 = new Button(), b3 = new Button();
    readonly string donnees = Chemins.Data;
    int port;
    Fabrique fab;
    Process serveur;
    Action a1, a2, a3;
    readonly LinkLabel maj = new LinkLabel();
    Action installerMaj;
    volatile bool enFabrication;
    const string DEPOT = "https://github.com/Ozibaldone/carte-3d-hyrule";      // dépôt GitHub dont les publications servent de mises à jour ; vide = pas de recherche

    [STAThread]
    public static int Main(string[] args) {
#if VELOPACK
        VelopackApp.Build().Run();      // en premier : installation, mise à jour et désinstallation passent par ici
#endif
        Application.EnableVisualStyles();
        int port; if (!int.TryParse(Chemins.Reglage("port", "8137"), out port)) port = 8137;
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--port") int.TryParse(args[i + 1], out port);
        Application.Run(new Lanceur(port));
        return 0;
    }

    Lanceur(int port) {
        this.port = port;
        Text = Chemins.T("Carte 3D d'Hyrule", "Hyrule 3D Map"); ClientSize = new Size(560, 350); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 9.5f); BackColor = Color.FromArgb(246, 246, 243);
        titre.SetBounds(20, 16, 520, 30); titre.Font = new Font("Segoe UI Semibold", 14f); titre.Text = Chemins.T("Carte 3D d'Hyrule", "Hyrule 3D Map");
        statut.SetBounds(20, 52, 520, 92);
        barre.SetBounds(20, 150, 520, 18); barre.Visible = false;
        etape.SetBounds(20, 172, 520, 20); etape.ForeColor = Color.FromArgb(70, 70, 70);
        sortie.SetBounds(20, 196, 520, 96); sortie.Multiline = true; sortie.ReadOnly = true; sortie.ScrollBars = ScrollBars.Vertical;
        sortie.Font = new Font("Consolas", 8.5f); sortie.Visible = false; sortie.BackColor = Color.White;
        foreach (Button b in new[] { b1, b2, b3 }) { b.SetBounds(0, 304, 150, 32); b.Visible = false; }
        b1.Click += (s, e) => { if (a1 != null) a1(); }; b2.Click += (s, e) => { if (a2 != null) a2(); }; b3.Click += (s, e) => { if (a3 != null) a3(); };
        maj.SetBounds(20, 310, 250, 20); maj.Visible = false;
        maj.LinkClicked += (s, e) => { if (installerMaj != null) installerMaj(); };
        Controls.AddRange(new Control[] { titre, statut, barre, etape, sortie, maj, b1, b2, b3 });
        Shown += (s, e) => { Demarrer(); ChercherMiseAJour(); };
        FormClosing += (s, e) => { if (fab != null) fab.Arreter(); ArreterServeur(); };
    }

    // boutons de droite à gauche : b1 (principal) le plus à droite
    void Boutons(string t1, Action f1, string t2 = null, Action f2 = null, string t3 = null, Action f3 = null) {
        a1 = f1; a2 = f2; a3 = f3; int x = 540;
        foreach (var p in new[] { Tuple.Create(b1, t1), Tuple.Create(b2, t2), Tuple.Create(b3, t3) }) {
            p.Item1.Visible = p.Item2 != null; if (p.Item2 == null) continue;
            p.Item1.Text = p.Item2; p.Item1.Width = Math.Max(110, TextRenderer.MeasureText(p.Item2, Font).Width + 28);
            x -= p.Item1.Width; p.Item1.Left = x; x -= 10;
        }
        AcceptButton = b1;
    }
    void Ui(Action f) { if (IsDisposed) return; if (InvokeRequired) BeginInvoke(f); else f(); }

    void Demarrer() {
        // 1. dossier du jeu
        if (!Chemins.EstLeJeu(Chemins.Jeu)) {
            statut.Text = Chemins.T("Où est le jeu ? Choisis le fichier totk.exe, dans le dossier où le jeu est installé.", "Where is the game? Pick the totk.exe file, in the folder where the game is installed.");
            while (true) {
                using (var d = new OpenFileDialog { Title = Chemins.T("Choisis totk.exe (le jeu)", "Pick totk.exe (the game)"), Filter = Chemins.T("Le jeu (totk.exe)|totk.exe|Tous les fichiers|*.*", "The game (totk.exe)|totk.exe|All files|*.*"), CheckFileExists = true, RestoreDirectory = true }) {
                    if (d.ShowDialog(this) != DialogResult.OK) { Close(); return; }
                    // totk.exe, ou un fichier du dossier romfs : le dossier du jeu est celui qui contient romfs
                    string dir = Path.GetDirectoryName(d.FileName);
                    if (!Chemins.EstLeJeu(dir) && Chemins.EstLeJeu(Path.GetDirectoryName(dir))) dir = Path.GetDirectoryName(dir);
                    if (Chemins.EstLeJeu(dir)) { Chemins.Jeu = Path.GetFullPath(dir).TrimEnd('\\'); Chemins.EcrireReglage("jeu", Chemins.Jeu); break; }
                    MessageBox.Show(this, Chemins.T("À côté de ce fichier, il manque romfs\\romfs.bin et romfs\\index.json.\nChoisis totk.exe dans le dossier où le jeu est installé.", "romfs\\romfs.bin and romfs\\index.json are missing next to this file.\nPick totk.exe in the folder where the game is installed."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
        // 2. libzstd
        if (Chemins.Zstd() == null) {
            statut.Text = Chemins.T("Il manque libzstd.dll, qui sert à lire les fichiers du jeu. Installe Git for Windows (elle est fournie avec), puis relance la carte.", "libzstd.dll, needed to read the game files, is missing. Install Git for Windows (it ships with it), then start the map again.");
            Boutons(Chemins.T("Télécharger Git", "Download Git"), () => Ouvrir("https://git-scm.com/download/win"), Chemins.T("Quitter", "Quit"), Close);
            return;
        }
        // 3. données
        fab = new Fabrique(donnees, Chemins.LangueJeu());
        fab.Ligne = s => Ui(() => { if (sortie.TextLength > 20000) sortie.Text = sortie.Text.Substring(10000); sortie.AppendText(s + "\r\n"); });
        fab.Avance = (n, total, lib) => Ui(() => { barre.Maximum = total; barre.Value = Math.Min(n, total); etape.Text = n < total ? Chemins.T("Étape ", "Step ") + (n + 1) + Chemins.T(" sur ", " of ") + total + Chemins.T(" : ", ": ") + lib : lib; });
        if (fab.ToutFait() || fab.DonneesAnciennes()) { OuvrirCarte(); return; }
        long libre = -1; try { libre = new DriveInfo(Path.GetPathRoot(donnees)).AvailableFreeSpace; } catch (Exception) { }
        statut.Text = Chemins.T("Les données de la carte sont à fabriquer à partir de tes fichiers du jeu : 5 à 15 minutes, environ 4,5 Go.", "The map data has to be built from your game files: 5 to 15 minutes, about 4.5 GB.")
            + (libre >= 0 ? Chemins.T("\nPlace libre : ", "\nFree space: ") + (libre / 1e9).ToString("0.#") + Chemins.T(" Go.", " GB.") : "") + (libre >= 0 && libre < 5e9 ? Chemins.T(" C'est trop juste : libère de la place d'abord.", " That is too little: free up some space first.") : "")
            + Chemins.T("\nJeu : ", "\nGame: ") + Chemins.Jeu;
        Boutons(Chemins.T("Fabriquer la carte", "Build the map"), Fabriquer, Chemins.T("Quitter", "Quit"), Close);
    }

    void Fabriquer() {
        statut.Text = Chemins.T("Fabrication des données de la carte. Tu peux laisser cette fenêtre de côté.", "Building the map data. You can leave this window aside.");
        barre.Visible = true; sortie.Visible = true; etape.Text = "";
        Boutons(Chemins.T("Arrêter", "Stop"), () => { fab.Arreter(); b1.Enabled = false; });
        b1.Enabled = true;
        new Thread(() => {
            enFabrication = true;
            bool ok = fab.Executer(false);
            enFabrication = false;
            Ui(() => {
                b1.Enabled = true;
                if (ok) { OuvrirCarte(); return; }
                statut.Text = fab.Erreur + Chemins.T("\nLe journal complet est dans work\\fabrication.log. Les étapes faites ne seront pas refaites.", "\nThe full log is in work\\fabrication.log. Finished steps will not be redone.");
                Boutons(Chemins.T("Réessayer", "Retry"), Fabriquer, Chemins.T("Voir le journal", "Open the log"), () => Ouvrir(fab.Journal), Chemins.T("Quitter", "Quit"), Close);
            });
        }) { IsBackground = true }.Start();
    }

    void OuvrirCarte() {
        barre.Visible = false; sortie.Visible = false; etape.Text = "";
        string url = "http://localhost:" + port + "/";
        if (!Repond(url)) {
            string exe = Path.Combine(Chemins.Projet, "serveur.exe");
            if (!File.Exists(exe)) { statut.Text = Chemins.T("serveur.exe manque à côté de ce programme : réinstalle la carte.", "serveur.exe is missing next to this program: reinstall the map."); Boutons(Chemins.T("Quitter", "Quit"), Close); return; }
            try {
                serveur = Process.Start(new ProcessStartInfo(exe, port + " \"" + Path.Combine(Chemins.Projet, "site") + "\"") {
                    WorkingDirectory = Chemins.Projet, UseShellExecute = false, CreateNoWindow = true });
            } catch (Exception x) { statut.Text = Chemins.T("Le serveur de la carte n'a pas démarré : ", "The map server did not start: ") + x.Message; Boutons(Chemins.T("Quitter", "Quit"), Close); return; }
            for (int i = 0; i < 50 && !Repond(url); i++) { if (serveur.HasExited) break; Thread.Sleep(100); }
            if (!Repond(url)) {
                statut.Text = Chemins.T("Le serveur de la carte n'a pas démarré (le port ", "The map server did not start (port ") + port + Chemins.T(" est peut-être pris par un autre programme ; « port= » dans local.ini pour en choisir un autre).", " may be used by another program; set port= in local.ini to pick another one).");
                Boutons(Chemins.T("Quitter", "Quit"), Close); return;
            }
        }
        Ouvrir(url);
        statut.Text = Chemins.T("La carte est ouverte dans ton navigateur : ", "The map is open in your browser: ") + url + Chemins.T("\nLaisse cette fenêtre ouverte pendant que tu t'en sers ; la fermer arrête la carte.", "\nKeep this window open while you use it; closing it stops the map.")
            + (Chemins.Ecritures ? "" : Chemins.T("\nÉcritures dans le jeu (tampons, balises, téléportation) : coupées.", "\nWriting to the game (stamps, pins, teleport): off."));
        Boutons(Chemins.T("Ouvrir la carte", "Open the map"), () => Ouvrir(url), Chemins.T("Refaire les données", "Rebuild the data"), Refaire, Chemins.T("Quitter", "Quit"), Close);
    }

    void Refaire() {
        if (MessageBox.Show(this, Chemins.T("Refaire toutes les données de la carte (5 à 15 minutes) ?", "Rebuild all the map data (5 to 15 minutes)?"), Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        ArreterServeur();      // il garde des fichiers ouverts
        try { string d = Path.Combine(donnees, ".etapes"); if (Directory.Exists(d)) Directory.Delete(d, true); } catch (Exception) { }
        Fabriquer();
    }

    // Carte installée : cherche une version plus récente, la télécharge sans rien interrompre, puis propose de l'installer
    // (le lien en bas à gauche). L'installer ferme la carte, remplace le programme et le relance ; les données restent.
    void ChercherMiseAJour() {
#if VELOPACK
        string depot = Chemins.Reglage("depot", DEPOT);
        if (string.IsNullOrEmpty(depot)) return;
        new Thread(() => {
            try {
                var mgr = new UpdateManager(new GithubSource(depot, null, false));
                if (!mgr.IsInstalled) return;
                var info = mgr.CheckForUpdatesAsync().GetAwaiter().GetResult();
                if (info == null) return;
                mgr.DownloadUpdatesAsync(info).GetAwaiter().GetResult();
                Ui(() => {
                    maj.Text = Chemins.T("Installer la version ", "Install version ") + info.TargetFullRelease.Version; maj.Visible = true;
                    installerMaj = () => {
                        if (enFabrication) { MessageBox.Show(this, Chemins.T("Attends la fin de la fabrication des données, ou arrête-la, avant d'installer la mise à jour.", "Wait for the data build to finish, or stop it, before installing the update."), Text); return; }
                        ArreterServeur();
                        mgr.ApplyUpdatesAndRestart(info);
                    };
                });
            } catch (Exception) { }      // pas de réseau, pas de publication : la carte marche sans
        }) { IsBackground = true }.Start();
#endif
    }

    void ArreterServeur() { try { if (serveur != null && !serveur.HasExited) serveur.Kill(); } catch (Exception) { } serveur = null; }
    static bool Repond(string url) {
        try { var r = (HttpWebRequest)WebRequest.Create(url + "partie.json?t=lanceur"); r.Timeout = 1500; using (r.GetResponse()) return true; }
        catch (Exception) { return false; }
    }
    static void Ouvrir(string cible) { try { Process.Start(new ProcessStartInfo(cible) { UseShellExecute = true }); } catch (Exception) { } }
}
