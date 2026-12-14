// Petit serveur web local pour la carte 3D (aucune installation requise).
//   serveur.exe [port] [dossier] [dossier des sauvegardes, pour les essais]   -> http://localhost:8137/
using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Collections.Generic;

public static class Serve {
    static Dictionary<string, string> mime = new Dictionary<string, string> {
        { ".html", "text/html; charset=utf-8" }, { ".js", "text/javascript; charset=utf-8" }, { ".css", "text/css; charset=utf-8" },
        { ".json", "application/json" }, { ".png", "image/png" }, { ".jpg", "image/jpeg" }, { ".svg", "image/svg+xml" }, { ".ico", "image/x-icon" }, { ".txt", "text/plain; charset=utf-8" }
    };
    static string root;
    public static string DataRoot;      // dossier servi sous data/ : Chemins.Data pour le site de la carte, <site>\data pour une copie d'essai

    public static int Main(string[] a) {
        int port = a.Length > 0 ? int.Parse(a[0]) : 8137;
        string env = Environment.GetEnvironmentVariable("PORT");
        if (a.Length == 0 && !string.IsNullOrEmpty(env)) port = int.Parse(env);
        root = Path.GetFullPath(a.Length > 1 ? a[1] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "site"));
        if (!root.EndsWith("\\")) root += "\\";
        DataRoot = string.Equals(root.TrimEnd('\\'), Path.Combine(Chemins.Projet, "site"), StringComparison.OrdinalIgnoreCase) ? Chemins.Data : Path.Combine(root, "data");
        string envData = Environment.GetEnvironmentVariable("CARTE_DATA");      // essais : un site copié ailleurs, les données de la carte
        if (!string.IsNullOrEmpty(envData)) DataRoot = Path.GetFullPath(envData);
        if (!DataRoot.EndsWith("\\")) DataRoot += "\\";
        if (a.Length > 2) Partie.Dossier = Path.GetFullPath(a[2]);
        HttpListener l = new HttpListener();
        l.Prefixes.Add("http://localhost:" + port + "/");
        try { l.Start(); } catch (HttpListenerException e) { Console.WriteLine("Impossible d'ouvrir le port " + port + " : " + e.Message); return 1; }
        Console.WriteLine("Carte 3D : http://localhost:" + port + "/   (dossier " + root + ")");
        Console.WriteLine("Jeu : " + Chemins.Jeu + (Chemins.Ecritures ? "   (ecritures dans le jeu : oui)" : "   (lecture seule ; ecritures=oui dans local.ini pour les tampons, balises et la teleportation)"));
        Console.WriteLine("Laisser cette fenetre ouverte ; Ctrl+C pour arreter.");
        while (true) {
            HttpListenerContext ctx = l.GetContext();
            ThreadPool.QueueUserWorkItem(Handle, ctx);
        }
    }

    static void Handle(object o) {
        HttpListenerContext ctx = (HttpListenerContext)o;
        try {
            string rel = Uri.UnescapeDataString(ctx.Request.Url.AbsolutePath).TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            if (rel == "partie.json") {      // progression de la partie, lue dans la sauvegarde la plus recente (partie.cs)
                // « ecrire » : la carte peut-elle écrire dans le jeu (local.ini, chemins.cs) ; la page ne propose les écritures que si oui
                string pj = Partie.Json(root, ctx.Request.QueryString["t"] ?? "");
                if (pj.StartsWith("{")) pj = "{\"ecrire\":" + (Chemins.Ecritures ? "true" : "false") + (pj.Length > 2 ? "," : "") + pj.Substring(1);
                byte[] j = System.Text.Encoding.UTF8.GetBytes(pj);
                ctx.Response.ContentType = "application/json";
                ctx.Response.Headers["Cache-Control"] = "no-store";
                ctx.Response.ContentLength64 = j.Length;
                ctx.Response.OutputStream.Write(j, 0, j.Length);
                ctx.Response.Close(); return;
            }
            // écritures dans le jeu (tampons, balises, téléportation) : refusées sauf « ecritures=oui » dans local.ini
            if ((rel == "tampon" || rel == "balise" || rel == "teleporter") && !Chemins.Ecritures) {
                byte[] j = System.Text.Encoding.UTF8.GetBytes("{\"ok\":false,\"raison\":\"ecritures coupees\"}");
                ctx.Response.StatusCode = 403; ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = j.Length; ctx.Response.OutputStream.Write(j, 0, j.Length);
                ctx.Response.Close(); return;
            }
            if (rel == "tampon") {      // pose ou retire un tampon dans la sauvegarde (partie.cs) : seule route qui ecrit
                // POST avec l'en-tete X-Carte : une autre page web ouverte dans le navigateur ne peut pas l'envoyer
                string rep = "{\"ok\":false,\"raison\":\"demande\"}";
                if (ctx.Request.HttpMethod == "POST" && ctx.Request.Headers["X-Carte"] == "1") {
                    System.Collections.Specialized.NameValueCollection q = ctx.Request.QueryString;
                    System.Globalization.CultureInfo ci = System.Globalization.CultureInfo.InvariantCulture;
                    int genre, niveau, i; float x, z, y;
                    int.TryParse(q["type"] ?? "0", out genre); int.TryParse(q["niveau"] ?? "1", out niveau); if (!int.TryParse(q["i"] ?? "-1", out i)) i = -1;
                    if (float.TryParse(q["x"] ?? "", System.Globalization.NumberStyles.Float, ci, out x) && float.TryParse(q["z"] ?? "", System.Globalization.NumberStyles.Float, ci, out z))
                    {
                        if (!float.TryParse(q["y"] ?? "", System.Globalization.NumberStyles.Float, ci, out y)) y = float.NaN;      // altitude du point clique, si la page la connait
                        rep = Partie.Tampon(root, q["op"] ?? "", genre, x, z, niveau, i, y);
                    }
                } else ctx.Response.StatusCode = 400;
                byte[] j = System.Text.Encoding.UTF8.GetBytes(rep);
                ctx.Response.ContentType = "application/json";
                ctx.Response.Headers["Cache-Control"] = "no-store";
                ctx.Response.ContentLength64 = j.Length;
                ctx.Response.OutputStream.Write(j, 0, j.Length);
                ctx.Response.Close(); return;
            }
            if (rel == "balise") {      // pose ou retire une balise du jeu (partie.cs, direct.cs), comme « tampon »
                string rep = "{\"ok\":false,\"raison\":\"demande\"}";
                if (ctx.Request.HttpMethod == "POST" && ctx.Request.Headers["X-Carte"] == "1") {
                    System.Collections.Specialized.NameValueCollection q = ctx.Request.QueryString;
                    System.Globalization.CultureInfo ci = System.Globalization.CultureInfo.InvariantCulture;
                    System.Globalization.NumberStyles fl = System.Globalization.NumberStyles.Float;
                    int genre, i; float x, y, z;
                    int.TryParse(q["type"] ?? "0", out genre); if (!int.TryParse(q["i"] ?? "-1", out i)) i = -1;
                    if (!float.TryParse(q["y"] ?? "", fl, ci, out y)) y = 0;
                    if (float.TryParse(q["x"] ?? "", fl, ci, out x) && float.TryParse(q["z"] ?? "", fl, ci, out z)) rep = Partie.Balise(root, q["op"] ?? "", genre, x, y, z, i);
                } else ctx.Response.StatusCode = 400;
                byte[] j = System.Text.Encoding.UTF8.GetBytes(rep);
                ctx.Response.ContentType = "application/json";
                ctx.Response.Headers["Cache-Control"] = "no-store";
                ctx.Response.ContentLength64 = j.Length;
                ctx.Response.OutputStream.Write(j, 0, j.Length);
                ctx.Response.Close(); return;
            }
            if (rel == "teleporter") {      // teleporte Link a un sanctuaire ou une tour debloque (suivi.cs, classe Teleport) : ecrit dans la memoire du jeu
                // POST avec l'en-tete X-Carte, comme « tampon » ; ?id=Dungeon011, Tower07...
                string rep = "{\"ok\":false,\"raison\":\"demande\"}";
                if (ctx.Request.HttpMethod == "POST" && ctx.Request.Headers["X-Carte"] == "1") rep = Teleport.Aller(root, ctx.Request.QueryString["id"]);
                else ctx.Response.StatusCode = 400;
                byte[] j = System.Text.Encoding.UTF8.GetBytes(rep);
                ctx.Response.ContentType = "application/json";
                ctx.Response.Headers["Cache-Control"] = "no-store";
                ctx.Response.ContentLength64 = j.Length;
                ctx.Response.OutputStream.Write(j, 0, j.Length);
                ctx.Response.Close(); return;
            }
            if (rel == "suivi.json" || rel == "entites.json" || rel == "acteurs.json" || rel == "dragons.json") {      // Link, ou toutes les entites, lus dans le jeu en cours (suivi.cs)
                byte[] j = System.Text.Encoding.UTF8.GetBytes(rel == "suivi.json" ? Suivi.Json() : rel == "entites.json" ? Suivi.Entites() : rel == "dragons.json" ? Partie.Dragons(root) : Suivi.Acteurs());
                ctx.Response.ContentType = "application/json";
                ctx.Response.Headers["Cache-Control"] = "no-store";
                ctx.Response.ContentLength64 = j.Length;
                ctx.Response.OutputStream.Write(j, 0, j.Length);
                ctx.Response.Close(); return;
            }
            if (rel == "") rel = "index.html";
            bool don = rel.StartsWith("data" + Path.DirectorySeparatorChar);      // les données peuvent vivre hors du site (carte installée)
            string dir = don ? DataRoot : root;
            string full = Path.GetFullPath(Path.Combine(dir, don ? rel.Substring(5) : rel));
            if (!full.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) {
                ctx.Response.StatusCode = 404; ctx.Response.Close(); return;
            }
            string type; if (!mime.TryGetValue(Path.GetExtension(full).ToLowerInvariant(), out type)) type = "application/octet-stream";
            ctx.Response.ContentType = type;
            // les tuiles ne changent pas ; le code du site, lui, doit toujours etre relu
            ctx.Response.Headers["Cache-Control"] = rel.StartsWith("data" + Path.DirectorySeparatorChar) && (rel.EndsWith(".png") || rel.EndsWith(".jpg")) ? "max-age=86400" : "no-cache";
            byte[] b = File.ReadAllBytes(full);
            ctx.Response.ContentLength64 = b.Length;
            if (ctx.Request.HttpMethod != "HEAD") ctx.Response.OutputStream.Write(b, 0, b.Length);
            ctx.Response.Close();
        } catch (Exception) {
            try { ctx.Response.Abort(); } catch (Exception) { }
        }
    }
}
