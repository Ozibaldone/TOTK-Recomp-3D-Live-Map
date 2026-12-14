// Lanceur de la carte (« Carte 3D.exe », à double-cliquer) : trouve le dossier du jeu (ou le demande et le note dans
// local.ini), vérifie libzstd, fabrique les données qui manquent (tools\etapes.txt, avec une barre d'avancement), puis
// démarre le serveur et ouvre la carte.
//   Carte 3D.exe [--port N]      (port : « port= » de local.ini, sinon 8137)
//   Carte 3D.exe --quitter       demande au lanceur déjà en marche de s'arrêter (comme « Quitter » du menu de l'icône)
// Une fois la carte lancée, le lanceur n'a plus de fenêtre : il reste dans la zone de notification (icône près de
// l'horloge), d'où l'on rouvre la carte, en fenêtre d'application ou dans le navigateur, et d'où « Quitter » arrête le
// serveur. La fenêtre ne se montre que s'il y a quelque chose à demander ou à dire : dossier du jeu, fabrication des
// données, erreur, ou « Données et réglages… » du menu de l'icône. La fermer la cache.
// La fenêtre d'application est le mode « --app » de Chrome, Edge, Brave ou Vivaldi (le navigateur par défaut s'il en
// est un, sinon Edge) : même moteur, même carte graphique et mêmes réglages de la carte que dans un onglet, sans rien
// embarquer. Avec un autre navigateur et sans Edge, la carte s'ouvre dans un onglet.
// Relancer le programme pendant qu'il tourne rouvre la carte au lieu d'en démarrer un second.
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
using Microsoft.Win32;
#if VELOPACK
using Velopack;
using Velopack.Sources;
#endif

public class Lanceur : Form {
    const string NOM = "TOTK Recomp 3D Live Map";
    const string DEPOT = "https://github.com/Ozibaldone/TOTK-Recomp-3D-Live-Map";      // dépôt GitHub dont les publications servent de mises à jour ; vide = pas de recherche
    readonly Label titre = new Label(), statut = new Label(), etape = new Label();
    readonly ProgressBar barre = new ProgressBar();
    readonly TextBox sortie = new TextBox();
    readonly Button b1 = new Button(), b2 = new Button(), b3 = new Button();
    readonly string donnees = Chemins.Data;
    readonly int port;
    readonly string url;
    Fabrique fab;
    Process serveur;
    Action a1, a2, a3;
    readonly LinkLabel maj = new LinkLabel();
    Action installerMaj;
    volatile bool enFabrication;
    // zone de notification
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ToolStripMenuItem mCarte = new ToolStripMenuItem(), mNav = new ToolStripMenuItem(), mDefaut = new ToolStripMenuItem(),
        mMaj = new ToolStripMenuItem();
    bool carteLancee, quitte;

    [STAThread]
    public static int Main(string[] args) {
#if VELOPACK
        VelopackApp.Build().Run();      // en premier : installation, mise à jour et désinstallation passent par ici
#endif
        int port; if (!int.TryParse(Chemins.Reglage("port", "8137"), out port)) port = 8137;
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--port") int.TryParse(args[i + 1], out port);
        bool arret = Array.IndexOf(args, "--quitter") >= 0;
        // une seule instance par port : la seconde demande à la première de rouvrir la carte, puis sort
        string cle = "TotkRecomp3DLiveMap." + port;
        bool premier;
        using (new Mutex(true, cle + ".instance", out premier)) {
            if (!premier) { try { using (var e = EventWaitHandle.OpenExisting(cle + (arret ? ".quitter" : ".ouvrir"))) e.Set(); } catch (Exception) { } return 0; }
            if (arret) return 0;      // rien ne tourne
            Application.EnableVisualStyles();
            var f = new Lanceur(port);
            IntPtr h = f.Handle;      // crée la poignée sans montrer la fenêtre : Ui() marche fenêtre cachée
            var ouvrir = new EventWaitHandle(false, EventResetMode.AutoReset, cle + ".ouvrir");
            new Thread(() => { while (true) { ouvrir.WaitOne(); f.Ui(() => { if (f.carteLancee) f.OuvrirDefaut(); else f.Montrer(); }); } }) { IsBackground = true }.Start();
            var quitter = new EventWaitHandle(false, EventResetMode.AutoReset, cle + ".quitter");
            new Thread(() => { quitter.WaitOne(); f.Ui(f.Quitter); }) { IsBackground = true }.Start();
            f.Demarrer();
            f.ChercherMiseAJour();
            if (!f.quitte) Application.Run();
            f.tray.Visible = false;      // sinon l'icône reste jusqu'au passage de la souris
        }
        return 0;
    }

    Lanceur(int port) {
        this.port = port; url = "http://localhost:" + port + "/";
        Text = NOM; ClientSize = new Size(560, 350); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 9.5f); BackColor = Color.FromArgb(246, 246, 243);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        titre.SetBounds(20, 16, 520, 30); titre.Font = new Font("Segoe UI Semibold", 14f); titre.Text = NOM;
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
        // fermer la fenêtre la cache quand la carte tourne (elle reste dans la zone de notification) ; sinon c'est quitter
        FormClosing += (s, e) => { if (quitte) return; e.Cancel = true; if (carteLancee) { Hide(); Bulle(); } else BeginInvoke((Action)Quitter); };

        // icône de la zone de notification et son menu
        mCarte.Text = Chemins.T("Ouvrir la carte", "Open the map"); mCarte.Font = new Font(mCarte.Font, FontStyle.Bold); mCarte.Click += (s, e) => OuvrirFenetre();
        mNav.Text = Chemins.T("Ouvrir dans le navigateur", "Open in the browser"); mNav.Click += (s, e) => Ouvrir(url);
        mDefaut.Text = Chemins.T("Au lancement : dans le navigateur", "On launch: in the browser"); mDefaut.CheckOnClick = true;
        mDefaut.Checked = DansLeNavigateur();
        mDefaut.Click += (s, e) => { try { Chemins.EcrireReglage("ouverture", mDefaut.Checked ? "navigateur" : "fenetre"); } catch (Exception) { } };
        mMaj.Visible = false; mMaj.Click += (s, e) => { if (installerMaj != null) installerMaj(); };
        var reglages = new ToolStripMenuItem(Chemins.T("Données et réglages…", "Data and settings…")); reglages.Click += (s, e) => Montrer();
        var quitter = new ToolStripMenuItem(Chemins.T("Quitter", "Quit")); quitter.Click += (s, e) => Quitter();
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[] { mCarte, mNav, new ToolStripSeparator(), mDefaut, reglages, mMaj, new ToolStripSeparator(), quitter });
        mCarte.Enabled = mNav.Enabled = false;      // jusqu'à ce que la carte tourne
        tray.Icon = Icon ?? SystemIcons.Application; tray.Text = NOM; tray.ContextMenuStrip = menu; tray.Visible = true;
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) { if (carteLancee) OuvrirDefaut(); else Montrer(); } };
        tray.BalloonTipClicked += (s, e) => { if (installerMaj != null && mMaj.Visible) Montrer(); };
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
    void Montrer() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    void Quitter() {
        if (quitte) return; quitte = true;
        if (fab != null) fab.Arreter(); ArreterServeur();
        tray.Visible = false;
        Application.Exit();
    }
    // dit une seule fois (local.ini) que le programme continue dans la zone de notification
    void Bulle() {
        if (Chemins.Reglage("bulle", "") == "vue") return;
        try { Chemins.EcrireReglage("bulle", "vue"); } catch (Exception) { }
        tray.ShowBalloonTip(6000, NOM, Chemins.T("La carte tourne en arrière-plan. Cette icône la rouvre ; clic droit, puis « Quitter », pour l'arrêter.",
            "The map keeps running in the background. This icon reopens it; right-click, then \"Quit\", to stop it."), ToolTipIcon.Info);
    }

    void Demarrer() {
        // 1. dossier du jeu
        if (!Chemins.EstLeJeu(Chemins.Jeu)) {
            Montrer();
            statut.Text = Chemins.T("Où est le jeu ? Choisis le fichier totk.exe, dans le dossier où le jeu est installé.", "Where is the game? Pick the totk.exe file, in the folder where the game is installed.");
            while (true) {
                using (var d = new OpenFileDialog { Title = Chemins.T("Choisis totk.exe (le jeu)", "Pick totk.exe (the game)"), Filter = Chemins.T("Le jeu (totk.exe)|totk.exe|Tous les fichiers|*.*", "The game (totk.exe)|totk.exe|All files|*.*"), CheckFileExists = true, RestoreDirectory = true }) {
                    if (d.ShowDialog(this) != DialogResult.OK) { Quitter(); return; }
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
            Montrer();
            statut.Text = Chemins.T("Il manque libzstd.dll, qui sert à lire les fichiers du jeu. Installe Git for Windows (elle est fournie avec), puis relance la carte.", "libzstd.dll, needed to read the game files, is missing. Install Git for Windows (it ships with it), then start the map again.");
            Boutons(Chemins.T("Télécharger Git", "Download Git"), () => Ouvrir("https://git-scm.com/download/win"), Chemins.T("Quitter", "Quit"), Quitter);
            return;
        }
        // 3. données
        fab = new Fabrique(donnees, Chemins.LangueJeu());
        fab.Ligne = s => Ui(() => { if (sortie.TextLength > 20000) sortie.Text = sortie.Text.Substring(10000); sortie.AppendText(s + "\r\n"); });
        fab.Avance = (n, total, lib) => Ui(() => { barre.Maximum = total; barre.Value = Math.Min(n, total); etape.Text = n < total ? Chemins.T("Étape ", "Step ") + (n + 1) + Chemins.T(" sur ", " of ") + total + Chemins.T(" : ", ": ") + lib : lib; });
        if (fab.ToutFait() || fab.DonneesAnciennes()) { LancerCarte(); return; }
        Montrer();
        long libre = -1; try { libre = new DriveInfo(Path.GetPathRoot(donnees)).AvailableFreeSpace; } catch (Exception) { }
        statut.Text = Chemins.T("Les données de la carte sont à fabriquer à partir de tes fichiers du jeu : 5 à 15 minutes, environ 4,5 Go.", "The map data has to be built from your game files: 5 to 15 minutes, about 4.5 GB.")
            + (libre >= 0 ? Chemins.T("\nPlace libre : ", "\nFree space: ") + (libre / 1e9).ToString("0.#") + Chemins.T(" Go.", " GB.") : "") + (libre >= 0 && libre < 5e9 ? Chemins.T(" C'est trop juste : libère de la place d'abord.", " That is too little: free up some space first.") : "")
            + Chemins.T("\nJeu : ", "\nGame: ") + Chemins.Jeu;
        Boutons(Chemins.T("Fabriquer la carte", "Build the map"), Fabriquer, Chemins.T("Quitter", "Quit"), Quitter);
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
                if (ok) { LancerCarte(); return; }
                Montrer();
                statut.Text = fab.Erreur + Chemins.T("\nLe journal complet est dans work\\fabrication.log. Les étapes faites ne seront pas refaites.", "\nThe full log is in work\\fabrication.log. Finished steps will not be redone.");
                Boutons(Chemins.T("Réessayer", "Retry"), Fabriquer, Chemins.T("Voir le journal", "Open the log"), () => Ouvrir(fab.Journal), Chemins.T("Quitter", "Quit"), Quitter);
            });
        }) { IsBackground = true }.Start();
    }

    // Démarre le serveur, ouvre la carte et range la fenêtre : il ne reste que l'icône de la zone de notification.
    void LancerCarte() {
        barre.Visible = false; sortie.Visible = false; etape.Text = "";
        if (!Repond(url)) {
            string exe = Path.Combine(Chemins.Projet, "serveur.exe"), err = null;
            if (!File.Exists(exe)) err = Chemins.T("serveur.exe manque à côté de ce programme : réinstalle la carte.", "serveur.exe is missing next to this program: reinstall the map.");
            else try {
                serveur = Process.Start(new ProcessStartInfo(exe, port + " \"" + Path.Combine(Chemins.Projet, "site") + "\"") {
                    WorkingDirectory = Chemins.Projet, UseShellExecute = false, CreateNoWindow = true });
                for (int i = 0; i < 50 && !Repond(url); i++) { if (serveur.HasExited) break; Thread.Sleep(100); }
                if (!Repond(url)) err = Chemins.T("Le serveur de la carte n'a pas démarré (le port ", "The map server did not start (port ") + port + Chemins.T(" est peut-être pris par un autre programme ; « port= » dans local.ini pour en choisir un autre).", " may be used by another program; set port= in local.ini to pick another one).");
            } catch (Exception x) { err = Chemins.T("Le serveur de la carte n'a pas démarré : ", "The map server did not start: ") + x.Message; }
            if (err != null) { ArreterServeur(); Montrer(); statut.Text = err; Boutons(Chemins.T("Quitter", "Quit"), Quitter); return; }
        }
        carteLancee = true; mCarte.Enabled = mNav.Enabled = true;
        statut.Text = Chemins.T("La carte tourne : ", "The map is running: ") + url
            + Chemins.T("\nTu peux fermer cette fenêtre : la carte reste disponible depuis l'icône de la zone de notification (près de l'horloge), où « Quitter » l'arrête.",
                        "\nYou can close this window: the map stays available from the notification area icon (near the clock), where \"Quit\" stops it.")
            + (Chemins.Ecritures ? "" : Chemins.T("\nÉcritures dans le jeu (tampons, balises, téléportation) : coupées.", "\nWriting to the game (stamps, pins, teleport): off."));
        Boutons(Chemins.T("Ouvrir la carte", "Open the map"), OuvrirDefaut, Chemins.T("Refaire les données", "Rebuild the data"), Refaire, Chemins.T("Quitter", "Quit"), Quitter);
        OuvrirDefaut();
        Hide(); Bulle();
    }

    void Refaire() {
        if (MessageBox.Show(this, Chemins.T("Refaire toutes les données de la carte (5 à 15 minutes) ?", "Rebuild all the map data (5 to 15 minutes)?"), Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        ArreterServeur();      // il garde des fichiers ouverts
        carteLancee = false; mCarte.Enabled = mNav.Enabled = false;
        try { string d = Path.Combine(donnees, ".etapes"); if (Directory.Exists(d)) Directory.Delete(d, true); } catch (Exception) { }
        Fabriquer();
    }

    // ── Ouvrir la carte ─────────────────────────────────────────────────────────────────────────────────────────────
    static bool DansLeNavigateur() { return Chemins.Reglage("ouverture", "fenetre").ToLowerInvariant().StartsWith("nav"); }
    // au lancement, au clic sur l'icône, au second lancement du programme : selon « ouverture= » de local.ini
    void OuvrirDefaut() { if (DansLeNavigateur()) Ouvrir(url); else OuvrirFenetre(); }
    // fenêtre d'application : le mode « --app » d'un navigateur Chromium ; à défaut, un onglet du navigateur par défaut
    void OuvrirFenetre() {
        string nav = NavigateurApp();
        if (nav != null) try { Process.Start(new ProcessStartInfo(nav, "--app=" + url + " --window-size=1440,900") { UseShellExecute = false }); return; } catch (Exception) { }
        Ouvrir(url);
    }
    // Le navigateur par défaut s'il connaît « --app » (Chrome, Edge, Brave, Vivaldi), sinon Edge, sinon rien.
    static string NavigateurApp() {
        try {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice")) {
                string id = k == null ? null : k.GetValue("ProgId") as string;
                if (!string.IsNullOrEmpty(id)) using (RegistryKey c = Registry.ClassesRoot.OpenSubKey(id + @"\shell\open\command")) {
                    string exe = ExeDe(c == null ? null : c.GetValue(null) as string);
                    if (exe != null && File.Exists(exe) && Array.IndexOf(new[] { "chrome.exe", "msedge.exe", "brave.exe", "vivaldi.exe" }, Path.GetFileName(exe).ToLowerInvariant()) >= 0) return exe;
                }
            }
        } catch (Exception) { }
        foreach (string v in new[] { "ProgramFiles(x86)", "ProgramFiles" }) {
            string b = Environment.GetEnvironmentVariable(v); if (string.IsNullOrEmpty(b)) continue;
            string e = Path.Combine(b, @"Microsoft\Edge\Application\msedge.exe"); if (File.Exists(e)) return e;
        }
        return null;
    }
    // le programme d'une ligne de commande du registre : « "C:\…\chrome.exe" --single-argument %1 »
    static string ExeDe(string cmd) {
        if (string.IsNullOrEmpty(cmd)) return null;
        cmd = cmd.Trim();
        if (cmd[0] == '"') { int f = cmd.IndexOf('"', 1); return f > 1 ? cmd.Substring(1, f - 1) : null; }
        int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? cmd.Substring(0, i + 4) : null;
    }

    // Carte installée : cherche une version plus récente, la télécharge sans rien interrompre, puis propose de l'installer
    // (menu de l'icône, bulle, et lien en bas à gauche de la fenêtre). L'installer ferme la carte, remplace le programme
    // et le relance ; les données restent.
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
                    string lib = Chemins.T("Installer la version ", "Install version ") + info.TargetFullRelease.Version;
                    maj.Text = lib; maj.Visible = true; mMaj.Text = lib; mMaj.Visible = true;
                    installerMaj = () => {
                        if (enFabrication) { MessageBox.Show(this, Chemins.T("Attends la fin de la fabrication des données, ou arrête-la, avant d'installer la mise à jour.", "Wait for the data build to finish, or stop it, before installing the update."), Text); return; }
                        ArreterServeur(); tray.Visible = false;
                        mgr.ApplyUpdatesAndRestart(info);
                    };
                    tray.ShowBalloonTip(8000, NOM, Chemins.T("La version ", "Version ") + info.TargetFullRelease.Version + Chemins.T(" est prête : clic droit sur cette icône pour l'installer.", " is ready: right-click this icon to install it."), ToolTipIcon.Info);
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
