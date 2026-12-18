// Aurora: lanzador local de juegos pendientes.
// Servidor HTTP mínimo en 127.0.0.1 que sirve la interfaz (bin\index.html)
// y abre una ventana de Edge en modo aplicación. Se cierra solo al cerrar la ventana.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

public class GameEntry
{
    public string Title { get; set; }
    public string Exe { get; set; }      // relativo a la carpeta del juego
    public string AppId { get; set; }
    public string Img { get; set; }      // nombre de archivo en bin\img
    public bool ImageTried { get; set; }
    public string LastPlayed { get; set; } // ISO 8601, al lanzar desde la app
    public string Root { get; set; }       // carpeta que lo contiene; null = la carpeta principal
    public bool Steam { get; set; }        // instalado con Steam: se abre con steam:// y AppId de su manifiesto
    public bool CustomTitle { get; set; }  // nombre puesto a mano (⋯ → Cambiar el nombre): las tiendas ya no lo cambian
}

public class PassedEntry
{
    public string AppId { get; set; }
    public string Img { get; set; }
    public bool ImageTried { get; set; }
}

public class Db
{
    public Dictionary<string, GameEntry> Games { get; set; }
    public Dictionary<string, PassedEntry> Passed { get; set; } // clave: título normalizado
    public List<string> Order { get; set; }  // orden de Instalados puesto a mano (ids); null = alfabético
}

// Configuración leída de Aurora.ini (junto al .exe). Si no existe se crea con estos valores.
public class Config
{
    public static readonly string[] Themes = { "clasica", "boreal", "lavanda", "monograma", "ciclo" };
    public string Theme = "clasica";           // clasica (por defecto) | boreal | lavanda | monograma | ciclo (pasa por los cuatro)
    public string GamesFolder = "";            // vacío = carpeta del programa
    public string[] OtherFolders = new string[0]; // más carpetas de juegos, de solo lectura (p. ej. la biblioteca de Steam)
    public string PasadosFile = "Pasados.txt"; // relativo a la carpeta user_config del programa, o ruta completa
    public int Port = 47821;
    public string OnPassed = "mantener";       // mantener | papelera | borrar (borrar archivos solo si el usuario lo elige)
    public bool CleanFolders = true;
    // Quita "_b1234_ElEnemigos" y cualquier " - Web.NET/.com/..." del final (sin distinguir mayúsculas)
    public string FolderSuffix = @"(_b\d+_[A-Za-z]+|\s*-\s*[\w-]+\.(net|com|org|io|to|cc|me|ws))$";
    // Un patrón de ArchivosBasura es seguro si es un nombre exacto (sin * ni ?) que no sea de programa,
    // o "*.ext" con una extensión de las que nunca necesita un juego para arrancar.
    static readonly string[] SafeJunkExts = { ".url", ".txt", ".nfo", ".png", ".jpg", ".jpeg", ".gif", ".htm", ".html", ".lnk", ".website", ".diz", ".md", ".pdf" };
    public static bool SafeJunk(string pattern)
    {
        string ext = Path.GetExtension(pattern).ToLowerInvariant();
        if (pattern.IndexOfAny(new[] { '*', '?' }) < 0) return ext != ".exe" && ext != ".dll";
        return pattern.StartsWith("*.") && pattern.IndexOfAny(new[] { '*', '?' }, 1) < 0 && SafeJunkExts.Contains(ext);
    }
    public string[] JunkFiles = {
        "*.url", "_LEEME.txt", "elenemigos.png", "Read Me.txt", "Read-Me-Instructions.txt"
    };
    public string SteamCountry = "es";
    public string SteamLanguage = "spanish";
    public string SgdbKey = "";                // clave propia de SteamGridDB (vacía = la que trae Aurora)
    public int Particles = 100;                // estrellas del fondo, en % de la cantidad normal (0 = ninguna, máx. 1000)
    public string Browser = "edge";            // edge | predeterminado
    public bool Maximized = true;
    public bool ShowWanted = true;             // sección "Pendientes" (juegos que quieres jugar, sin instalar)

    public const string FileName = "Aurora.ini";
    public const string LegacyName = "MelloIncrementales";   // nombre del programa hasta la v1.2

    // v1.3: el programa pasó de llamarse MelloIncrementales a Aurora. Su .ini se renombra (sin la opción
    // Titulo, que ya no existe, y con los comentarios al día) para que nadie pierda su configuración.
    public static void MigrateLegacy(string appDir)
    {
        string path = Path.Combine(appDir, FileName), old = Path.Combine(appDir, LegacyName + ".ini");
        if (File.Exists(path) || !File.Exists(old)) return;
        var lines = File.ReadAllLines(old, Encoding.UTF8).ToList();
        int t = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*Titulo\s*=", RegexOptions.IgnoreCase));
        if (t >= 0) { lines.RemoveAt(t); if (t > 0 && lines[t - 1].Contains("Nombre que aparece arriba")) lines.RemoveAt(t - 1); }
        File.WriteAllText(path, string.Join("\r\n", lines).Replace(LegacyName, "Aurora"), new UTF8Encoding(true));
        try { File.Delete(old); } catch { }
    }

    public static Config Load(string appDir)
    {
        var c = new Config();
        string path = Path.Combine(appDir, FileName);
        if (!File.Exists(path)) { File.WriteAllText(path, c.ToIni(), new UTF8Encoding(true)); return c; }

        var present = new HashSet<string>();
        foreach (var raw in File.ReadAllLines(path, Encoding.UTF8)) {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
            int eq = line.IndexOf('='); if (eq < 0) continue;
            string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
            int sc = v.IndexOf(" ;"); if (sc >= 0) v = v.Substring(0, sc).Trim(); // comentario al final de la línea
            present.Add(k);
            c.Set(k, v);
        }
        c.AddMissingKeys(path, present);
        return c;
    }

    // Migración: si una versión nueva trae opciones que este .ini no tiene, se añaden al final
    // con su comentario y su valor por defecto. Lo que el usuario ya tenía no se toca nunca.
    void AddMissingKeys(string path, HashSet<string> present)
    {
        var missing = IniKeys.Keys.Where(k => !present.Contains(k)).ToList();
        if (missing.Count == 0) return;
        var defaults = new Config().ToIni().Split(new[] { "\r\n" }, StringSplitOptions.None);
        var add = new List<string> { "", "; ---- Opciones añadidas al actualizar (" + DateTime.Now.ToString("yyyy-MM-dd") + ") ----" };
        foreach (var k in missing) {
            int i = Array.FindIndex(defaults, l => l.StartsWith(IniKeys[k] + "=", StringComparison.OrdinalIgnoreCase));
            if (i < 0) continue;
            int start = i; while (start > 0 && defaults[start - 1].StartsWith(";") && !defaults[start - 1].StartsWith("; =")) start--;
            for (int j = start; j <= i; j++) add.Add(defaults[j]);
        }
        try { File.AppendAllText(path, "\r\n" + string.Join("\r\n", add) + "\r\n", new UTF8Encoding(false)); } catch { }
    }

    // Nombre canónico de cada clave del .ini (la clave interna va en minúsculas).
    public static readonly Dictionary<string, string> IniKeys = new Dictionary<string, string> {
        { "tema", "Tema" }, { "carpetajuegos", "CarpetaJuegos" }, { "otrascarpetas", "OtrasCarpetas" }, { "archivopasados", "ArchivoPasados" }, { "puerto", "Puerto" },
        { "almarcarpasado", "AlMarcarPasado" }, { "limpiarcarpetas", "LimpiarCarpetas" }, { "sufijocarpeta", "SufijoCarpeta" },
        { "archivosbasura", "ArchivosBasura" }, { "pais", "Pais" }, { "idioma", "Idioma" }, { "clavesteamgriddb", "ClaveSteamGridDB" }, { "particulas", "Particulas" }, { "navegador", "Navegador" }, { "maximizada", "Maximizada" }, { "mostrarpendientes", "MostrarPendientes" }
    };

    // Valida y aplica un valor. Devuelve el texto tal como debe quedar en el .ini, o null si no es válido.
    public string Set(string k, string v)
    {
        v = (v ?? "").Trim();
        switch (k) {
            case "tema": v = v.ToLowerInvariant(); if (!Themes.Contains(v)) return null; Theme = v; return v;
            case "carpetajuegos": GamesFolder = v; return v;
            case "otrascarpetas":
                OtherFolders = v.Split('|').Select(s => s.Trim().Trim('"').TrimEnd('\\'))
                    .Where(s => s != "" && s.IndexOfAny(Path.GetInvalidPathChars()) < 0 && s.IndexOfAny("*?".ToCharArray()) < 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                return string.Join("|", OtherFolders);
            case "archivopasados":
                if (v == "" || v.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null; PasadosFile = v; return v;
            case "puerto": int p; if (!int.TryParse(v, out p) || p <= 1024 || p >= 65536) return null; Port = p; return v;
            case "almarcarpasado": v = v.ToLowerInvariant(); if (v != "papelera" && v != "borrar" && v != "mantener") return null; OnPassed = v; return v;
            case "limpiarcarpetas": CleanFolders = Yes(v); return YesNo(CleanFolders);
            case "sufijocarpeta": FolderSuffix = v; return v;
            case "archivosbasura":
                var junk = v.Split('|').Select(s => Path.GetFileName(s.Trim())).Where(s => s != "").ToArray();
                if (junk.Any(j => !SafeJunk(j))) return null;   // se borran sin papelera: solo nombres exactos o *.url, *.txt…
                JunkFiles = junk; return string.Join("|", JunkFiles);
            case "pais": v = v.ToLowerInvariant(); if (!Regex.IsMatch(v, "^[a-z]{2}$")) return null; SteamCountry = v; return v;
            case "idioma": v = v.ToLowerInvariant(); if (!Regex.IsMatch(v, "^[a-z]+$")) return null; SteamLanguage = v; return v;
            case "clavesteamgriddb": if (v != "" && !Regex.IsMatch(v, "^[A-Za-z0-9]{16,64}$")) return null; SgdbKey = v; return v;
            case "particulas": int pc; if (!int.TryParse(v.TrimEnd('%'), out pc) || pc < 0 || pc > 1000) return null; Particles = pc; return pc.ToString();
            case "navegador": v = v.ToLowerInvariant(); if (v != "edge" && v != "predeterminado") return null; Browser = v; return v;
            case "maximizada": Maximized = Yes(v); return YesNo(Maximized);
            case "mostrarpendientes": ShowWanted = Yes(v); return YesNo(ShowWanted);
        }
        return null;
    }

    // Cambia (o añade) una clave del .ini respetando el resto del archivo y sus comentarios.
    public void SetIniValue(string appDir, string key, string value)
    {
        string path = Path.Combine(appDir, FileName);
        var lines = File.Exists(path) ? File.ReadAllLines(path, Encoding.UTF8).ToList() : ToIni().Split(new[] { "\r\n" }, StringSplitOptions.None).ToList();
        int i = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*" + Regex.Escape(key) + @"\s*=", RegexOptions.IgnoreCase));
        if (i >= 0) lines[i] = key + "=" + value;
        else {
            int g = lines.FindIndex(l => l.Trim().Equals("[General]", StringComparison.OrdinalIgnoreCase));
            lines.Insert(g >= 0 ? g + 1 : lines.Count, key + "=" + value);
        }
        File.WriteAllText(path, string.Join("\r\n", lines), new UTF8Encoding(true));
    }

    static bool Yes(string v) { v = v.ToLowerInvariant(); return v == "si" || v == "sí" || v == "true" || v == "1"; }
    static string YesNo(bool b) { return b ? "si" : "no"; }

    string ToIni()
    {
        return string.Join("\r\n", new[] {
            "; ================================================================",
            ";  Configuración de Aurora",
            ";  Edítalo con el Bloc de notas y vuelve a abrir el programa.",
            ";  Las líneas que empiezan por ; son comentarios.",
            "; ================================================================",
            "",
            "[General]",
            "; Carpeta donde están las carpetas de los juegos.",
            "; Vacío = la misma carpeta donde está Aurora.exe",
            "; Ejemplo: CarpetaJuegos=D:\\Juegos\\Pendientes",
            "; También se puede elegir desde el botón 📁 de abajo a la derecha en la app.",
            "CarpetaJuegos=" + GamesFolder,
            "; Otras carpetas de juegos, separadas por |  (por ejemplo la biblioteca de Steam).",
            "; Solo se leen: Aurora nunca renombra, limpia ni borra nada dentro de ellas,",
            "; y al marcar uno de sus juegos como pasado solo se oculta.",
            "; Ejemplo: OtrasCarpetas=D:\\SteamLibrary\\steamapps\\common|E:\\Juegos\\GOG",
            "OtrasCarpetas=" + string.Join("|", OtherFolders),
            "; Lista de juegos pasados (un título por línea).",
            "; Si no es una ruta completa, se guarda en la carpeta user_config del programa.",
            "ArchivoPasados=" + PasadosFile,
            "; Puerto interno del programa. Solo cámbialo si da problemas.",
            "Puerto=" + Port,
            "",
            "[Pasados]",
            "; Qué hacer con la carpeta del juego al marcarlo como pasado:",
            ";   mantener = dejarla donde está (solo se oculta). Por defecto: no se borra nada",
            ";   papelera = enviarla a la papelera de reciclaje (recuperable)",
            ";   borrar   = borrarla definitivamente",
            "AlMarcarPasado=" + OnPassed,
            "",
            "[Limpieza]",
            "; si = al encontrar juegos nuevos, limpiar el nombre de la carpeta",
            ";      y borrar los archivos de publicidad de la lista de abajo.",
            "LimpiarCarpetas=" + YesNo(CleanFolders),
            ";      También saca el juego si viene metido en una subcarpeta sola.",
            "; Texto a quitar del final del nombre de la carpeta (expresión regular).",
            "; Por defecto quita \"_b1234_ElEnemigos\" y cosas como \" - SteamGG.NET\".",
            "SufijoCarpeta=" + FolderSuffix,
            "; Archivos a borrar dentro de cada juego, separados por |  (admite * , ej. *.url)",
            "ArchivosBasura=" + string.Join("|", JunkFiles),
            "",
            "[Steam]",
            "; País (precios) e idioma (descripciones) de la información de Steam.",
            "Pais=" + SteamCountry,
            "Idioma=" + SteamLanguage,
            "; Si un juego no está en Steam se busca en GOG. Si tampoco, y pones aquí tu clave de",
            "; Clave de SteamGridDB (último recurso, solo la portada). Aurora ya trae una: déjalo vacío salvo que quieras usar la tuya.",
            "; Si pones una, este archivo no se sube al repositorio.",
            "ClaveSteamGridDB=" + SgdbKey,
            "",
            "[Ventana]",
            "; Colores de la app:",
            ";   clasica   = Aurora clásica (celeste y morado a partes iguales)",
            ";   boreal    = Noche boreal (azul marino, celeste y lila)",
            ";   lavanda   = Amanecer lavanda (morado con brillo celeste)",
            ";   monograma = Monograma (negro con celeste y violeta)",
            ";   ciclo     = Ciclo boreal (funde muy despacio un tema con el siguiente, sin parar)",
            "Tema=" + Theme,
            "; Estrellas del fondo, en % de la cantidad normal: 0 = ninguna, 100 = normal, 1000 = máximo.",
            "Particulas=" + Particles,
            "; edge = ventana propia sin barras | predeterminado = navegador por defecto",
            "Navegador=" + Browser,
            "Maximizada=" + YesNo(Maximized),
            "; Sección Pendientes: juegos que quieres jugar y aún no tienes instalados (lista en Pendientes.txt, en user_config, junto a Pasados.txt)",
            "MostrarPendientes=" + YesNo(ShowWanted),
            ""
        });
    }
}

// Selector de carpetas moderno de Windows (IFileOpenDialog con FOS_PICKFOLDERS), siempre encima.
public static class FolderPicker
{
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogCom { }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem item);

    const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_PATHMUSTEXIST = 0x800;
    const uint SIGDN_FILESYSPATH = 0x80058000;

    // Devuelve la carpeta elegida o null si se cancela. Se ejecuta en un hilo STA propio.
    public static string Pick(string title, string startFolder)
    {
        string result = null;
        var t = new Thread(() => {
            using (var owner = new System.Windows.Forms.Form {
                TopMost = true, ShowInTaskbar = false, FormBorderStyle = System.Windows.Forms.FormBorderStyle.None,
                StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen, Size = new System.Drawing.Size(1, 1), Opacity = 0 }) {
                owner.Show(); owner.Activate();
                try {
                    var dlg = (IFileDialog)new FileOpenDialogCom();
                    dlg.SetOptions(FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
                    dlg.SetTitle(title);
                    dlg.SetOkButtonLabel("Usar esta carpeta");
                    if (!string.IsNullOrEmpty(startFolder) && Directory.Exists(startFolder)) {
                        IShellItem start; SHCreateItemFromParsingName(startFolder, IntPtr.Zero, typeof(IShellItem).GUID, out start);
                        dlg.SetFolder(start);
                    }
                    if (dlg.Show(owner.Handle) == 0) {
                        IShellItem item; dlg.GetResult(out item);
                        item.GetDisplayName(SIGDN_FILESYSPATH, out result);
                    }
                } catch {
                    // Respaldo: el selector clásico
                    using (var fb = new System.Windows.Forms.FolderBrowserDialog { Description = title, SelectedPath = startFolder ?? "" })
                        if (fb.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK) result = fb.SelectedPath;
                }
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        return result;
    }
}

public static class App
{
    static Config cfg;
    static string AppDir, Root, DataDir, ImgDir, DbPath, PasadosPath, WantedPath;
    const string UserDirName = "user_config";   // Pasados.txt y Pendientes.txt: las listas de cada uno, fuera de la vista
    static Db db;
    static readonly object Lock = new object();
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    static DateTime lastPing = DateTime.Now;
    static readonly string[] ExeBlacklist = {
        "unitycrashhandler", "crashpad", "crashreport", "setup", "redist", "dxweb", "physx",
        "prereq", "unins", "dotnet", "vcredist", "steamclient_loader", "notification_helper"
    };
    static readonly string[] DirBlacklist = {
        "redist", "_commonredist", "commonredist", "directx", "monobleedingedge", "d3d12",
        "fix repair", "steam_settings", "licenses", "locales", "engine"
    };

    [STAThread]
    public static void Main()
    {
        AppDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        try { Config.MigrateLegacy(AppDir); }
        catch (Exception ex) { Fatal("No pude pasar tu configuración de " + Config.LegacyName + ".ini a " + Config.FileName + ":\n" + ex.Message); return; }
        try { cfg = Config.Load(AppDir); }
        catch (Exception ex) { Fatal("No pude leer " + Config.FileName + ":\n" + ex.Message); return; }

        SetRoot(cfg.GamesFolder);
        if (!Directory.Exists(Root)) {
            var answer = System.Windows.Forms.MessageBox.Show(
                "La carpeta de juegos no existe:\n" + Root + "\n\n¿Quieres elegir otra?",
                "Aurora", System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Warning);
            string picked = answer == System.Windows.Forms.DialogResult.Yes ? FolderPicker.Pick("Elige la carpeta de tus juegos", null) : null;
            string why = picked == null ? null : CheckGamesFolder(picked);
            if (picked == null || why != null) { if (why != null) Fatal(why); return; }
            SaveGamesFolder(picked);
        }
        DataDir = Path.Combine(AppDir, DataDirName);
        ImgDir = Path.Combine(DataDir, "img");
        DbPath = Path.Combine(DataDir, "games.json");
        // TLS 1.2 y, en Windows 11 (el primero que trae TLS 1.3 activado), también 1.3: egdata.app solo acepta 1.3.
        // 12288 = Tls13, que no existe en las referencias de .NET 4.0. En Windows 10 se queda en 1.2: allí pedir 1.3 rompe las conexiones.
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        try {
            int build; object cb = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", null);
            if (cb != null && int.TryParse(cb.ToString(), out build) && build >= 22000)
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
        } catch { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }

        // Si ya hay una instancia abierta, le pedimos que cierre su ventana y salga, y ocupamos su sitio.
        TcpListener listener = TryListen();
        string replaced = null;
        if (listener == null) {
            replaced = ReplaceOldInstance();
            listener = TryListen();
            if (listener == null) { Fatal("Hay otra copia de Aurora abierta que no se deja cerrar\n(o el puerto " + cfg.Port + " lo usa otro programa)."); return; }
        }

        // Con la copia anterior ya cerrada (sus logs y su perfil de Edge, libres): datos de _launcher → bin
        var moved = MigrateDataDir();
        Directory.CreateDirectory(ImgDir);
        InitLog();
        foreach (var note in moved) Log("INFO", note);

        Log("INFO", "Arranque · juegos en " + Root + " · pasados en " + PasadosPath + " · puerto " + cfg.Port);
        if (replaced != null) Log("INFO", "Cerrada la instancia anterior (" + replaced + ")");
        // Restos de una actualización: el .exe viejo ya no está en uso
        // (y los de antes del cambio de nombre, MelloIncrementales.exe y su .old; la copia vieja puede tardar
        //  un poco en soltarlos)
        new Thread(() => {
            foreach (var name in new[] { "Aurora.old.exe", Config.LegacyName + ".old.exe", Config.LegacyName + ".exe" }) {
                string old = Path.Combine(AppDir, name);
                for (int i = 0; i < 10 && File.Exists(old); i++) {
                    try { File.Delete(old); Log("INFO", "Borrado " + name + (name.EndsWith(".old.exe") ? ": actualización completada (v" + AppVersion + ")" : "")); }
                    catch (Exception ex) { if (i == 9) Warn("No pude borrar " + name + ": " + ex.Message); else Thread.Sleep(1000); }
                }
            }
        }) { IsBackground = true }.Start();
        InitUpdater();
        MigratePasados();
        EnsurePasados();
        LoadDb();
        // En cada arranque se reintenta buscar la imagen de los que no la tienen (y así quedan en el log)
        foreach (var g in db.Games.Values) if (g.Img == null) g.ImageTried = false;
        foreach (var p in db.Passed.Values) if (p.Img == null) p.ImageTried = false;
        lock (Lock) { Scan(); }
        OpenWindow();

        // Vigilante: si la ventana deja de dar señales, salimos.
        new Thread(() => {
            while (true) {
                Thread.Sleep(5000);
                if ((DateTime.Now - lastPing).TotalSeconds > 150) Environment.Exit(0);
            }
        }) { IsBackground = true }.Start();

        while (true) {
            var client = listener.AcceptTcpClient();
            new Thread(() => Handle(client)) { IsBackground = true }.Start();
        }
    }

    // ---------- Actualizaciones (solo si el programa está dentro de un clon de git) ----------
    public const string AppVersion = "1.20";
    static string GitExe;                       // null = sin git o sin .git: no hay actualizaciones
    static readonly object UpdLock = new object();
    static bool updBusy;
    static string updStatus = "off";            // off | ok | available | dirty | error
    static string[] updChanges = new string[0];
    static string localCommit = "";

    static void InitUpdater()
    {
        if (!Directory.Exists(Path.Combine(AppDir, ".git"))) { Log("INFO", "Sin carpeta .git: actualizaciones desactivadas"); return; }
        foreach (var cand in new[] { "git",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Git\cmd\git.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Git\cmd\git.exe") }) {
            try { if (RunProc(cand, "--version", AppDir, 10000).Item1 == 0) { GitExe = cand; break; } } catch { }
        }
        if (GitExe == null) { Warn("Hay carpeta .git pero no encuentro git instalado: actualizaciones desactivadas"); return; }
        localCommit = Git("rev-parse --short HEAD").Item2.Trim();
        Log("INFO", "Actualizaciones activadas (git en " + GitExe + ", commit " + localCommit + ")");
        new Thread(() => {
            Thread.Sleep(5000);
            while (true) { CheckUpdates(); Thread.Sleep(TimeSpan.FromMinutes(30)); }
        }) { IsBackground = true }.Start();
    }

    static Tuple<int, string> RunProc(string file, string args, string dir, int timeoutMs)
    {
        var psi = new ProcessStartInfo(file, args) {
            WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0"; // nunca pedir credenciales: si falla, falla
        using (var p = Process.Start(psi)) {
            var err = p.StandardError.ReadToEndAsync();
            string output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return Tuple.Create(-1, "tiempo agotado"); }
            return Tuple.Create(p.ExitCode, output + err.Result);
        }
    }

    static Tuple<int, string> Git(string args) { return RunProc(GitExe, args, AppDir, 120000); }

    static void CheckUpdates()
    {
        if (GitExe == null || updBusy) return;
        try {
            var f = Git("fetch --quiet origin");
            if (f.Item1 != 0) { SetUpd("error", null); Warn("Actualizaciones: git fetch falló: " + f.Item2.Trim()); return; }
            string branch = Git("rev-parse --abbrev-ref HEAD").Item2.Trim();
            var log = Git("log --format=%s HEAD..origin/" + branch);
            var changes = log.Item2.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();
            if (changes.Length == 0) { SetUpd("ok", changes); return; }
            // Cambios locales en archivos versionados: no actualizamos para no pisar nada (caso del desarrollador)
            if (Git("status --porcelain --untracked-files=no").Item2.Trim() != "") { SetUpd("dirty", changes); return; }
            if (updStatus != "available") Log("INFO", "Actualización disponible: " + changes.Length + " cambio(s)");
            SetUpd("available", changes);
        } catch (Exception ex) { SetUpd("error", null); Warn("Actualizaciones: " + ex.Message); }
    }

    static void SetUpd(string status, string[] changes) { lock (UpdLock) { updStatus = status; if (changes != null) updChanges = changes; } }

    static object UpdateInfo()
    {
        lock (UpdLock) return new { status = updStatus, busy = updBusy, changes = updChanges.Take(15).ToArray(), count = updChanges.Length };
    }

    static string ExePath { get { return Path.Combine(AppDir, "Aurora.exe"); } }
    static string OldExePath { get { return Path.Combine(AppDir, "Aurora.old.exe"); } }

    // Paso 1: traer los cambios. El .exe va compilado en el repositorio, pero el que está en marcha
    // no se puede sobrescribir: se renombra a .old (eso sí se puede) y git deja el nuevo en su sitio.
    static object UpdatePull()
    {
        if (GitExe == null || updStatus != "available" || updBusy) return new { ok = false, error = "No hay actualización disponible" };
        updBusy = true;
        Log("INFO", "Actualizando: git pull");
        try {
            if (File.Exists(OldExePath)) File.Delete(OldExePath);
            if (File.Exists(ExePath)) File.Move(ExePath, OldExePath);
            // Si el .exe está versionado, se restaura el de HEAD para que el árbol quede limpio antes del pull
            if (Git("ls-files --error-unmatch Aurora.exe").Item1 == 0) Git("checkout -- Aurora.exe");
            var r = Git("pull --ff-only --quiet");
            if (r.Item1 != 0) throw new Exception("git pull falló: " + r.Item2.Trim());
        } catch (Exception ex) {
            RestoreOldExe();
            updBusy = false;
            Error("Actualizar: " + ex.Message);
            return new { ok = false, error = "No pude descargar los cambios; sigues con la versión actual (mira el log)" };
        }
        return new { ok = true };
    }

    static void RestoreOldExe()
    {
        try { if (!File.Exists(ExePath) && File.Exists(OldExePath)) File.Move(OldExePath, ExePath); } catch { }
    }

    // Paso 2: comprobar que el pull ha traído el .exe nuevo (siempre va compilado en el repositorio:
    // aquí nunca se compila nada) y relanzar.
    static object UpdateBuild()
    {
        if (!updBusy) return new { ok = false, error = "Primero hay que descargar" };
        string exe = ExePath;
        try {
            if (!File.Exists(exe)) throw new Exception("el repositorio no trae " + Path.GetFileName(exe));
        } catch (Exception ex) {
            RestoreOldExe();
            updBusy = false;
            Error("Actualizar: " + ex.Message);
            return new { ok = false, error = "No pude preparar la versión nueva; sigues con la actual (mira el log)" };
        }
        Log("INFO", "Actualizado: lanzando la versión nueva");
        // Tras responder, se lanza la nueva copia: ella cierra esta ventana y esta copia.
        new Thread(() => { Thread.Sleep(600); try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = AppDir, UseShellExecute = true }); }
            catch (Exception ex) { Error("Actualizar: no pude lanzar la versión nueva: " + ex.Message); updBusy = false; } }) { IsBackground = true }.Start();
        return new { ok = true };
    }

    // ---------- Carpeta de juegos ----------
    static void SetRoot(string folder)
    {
        Root = string.IsNullOrWhiteSpace(folder) ? AppDir : Path.GetFullPath(Path.Combine(AppDir, folder)).TrimEnd('\\');
        if (Root.EndsWith(":")) Root += "\\";
        // El archivo de pasados es local del programa (en user_config), no de la carpeta de juegos
        PasadosPath = Path.IsPathRooted(cfg.PasadosFile) ? cfg.PasadosFile : Path.Combine(AppDir, UserDirName, cfg.PasadosFile);
        // Pendientes (juegos que quieres jugar) va al lado de Pasados.txt
        WantedPath = Path.Combine(Path.GetDirectoryName(PasadosPath) ?? AppDir, "Pendientes.txt");
    }

    // La limpieza renombra carpetas y borra archivos: no la dejamos actuar sobre carpetas del sistema.
    static string CheckGamesFolder(string dir)
    {
        if (!Directory.Exists(dir)) return "La carpeta no existe:\n" + dir;
        string full = Path.GetFullPath(dir).TrimEnd('\\');
        Func<Environment.SpecialFolder, string> sf = f => (Environment.GetFolderPath(f) ?? "").TrimEnd('\\');
        var forbidden = new[] {
            sf(Environment.SpecialFolder.Windows), sf(Environment.SpecialFolder.ProgramFiles), sf(Environment.SpecialFolder.ProgramFilesX86),
            sf(Environment.SpecialFolder.UserProfile), sf(Environment.SpecialFolder.MyDocuments), sf(Environment.SpecialFolder.Desktop),
            Path.GetDirectoryName(sf(Environment.SpecialFolder.UserProfile)) ?? "", AppDir
        };
        bool insideApp = (full + "\\").StartsWith(AppDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        if (Path.GetPathRoot(full).TrimEnd('\\') == full || insideApp || forbidden.Any(f => f != "" && string.Equals(f, full, StringComparison.OrdinalIgnoreCase)))
            return "Esa carpeta no puede ser la de juegos:\n" + full + "\n\nElige una carpeta dedicada solo a los juegos (por ejemplo D:\\Juegos\\Pendientes).";
        return null;
    }

    static void SaveGamesFolder(string dir)
    {
        cfg.GamesFolder = dir;
        cfg.SetIniValue(AppDir, "CarpetaJuegos", dir);
        SetRoot(dir);
        exeNamesCache.Clear();
        EnsurePasados();
    }

    // Pasados.txt y Pendientes.txt van en user_config. Versiones anteriores los guardaban junto al .exe
    // (hasta la 1.19) o, el de pasados, en la carpeta de juegos: se traen solos.
    static void MigratePasados()
    {
        if (Path.IsPathRooted(cfg.PasadosFile)) return;
        try { Directory.CreateDirectory(Path.Combine(AppDir, UserDirName)); }
        catch (Exception ex) { Error("No pude crear la carpeta " + UserDirName + ": " + ex.Message); return; }
        MoveOldList(Path.Combine(AppDir, cfg.PasadosFile), PasadosPath);
        MoveOldList(Path.Combine(Root, cfg.PasadosFile), PasadosPath);
        MoveOldList(Path.Combine(AppDir, "Pendientes.txt"), WantedPath);
    }
    static void MoveOldList(string old, string now)
    {
        if (File.Exists(now) || !File.Exists(old) || string.Equals(Path.GetFullPath(old), Path.GetFullPath(now), StringComparison.OrdinalIgnoreCase)) return;
        try { File.Move(old, now); Log("INFO", "Lista movida de " + old + " a " + now); }
        catch (Exception ex) {
            try { File.Copy(old, now); Warn("No pude mover " + old + " (" + ex.Message + "); lo he copiado a " + now); }
            catch (Exception ex2) { Error("No pude traer " + old + ": " + ex2.Message); }
        }
    }

    // Si no existe el archivo de pasados, se crea vacío (solo si su carpeta existe: no inventamos rutas).
    static void EnsurePasados()
    {
        try {
            if (File.Exists(PasadosPath)) return;
            string dir = Path.GetDirectoryName(PasadosPath);
            if (!Path.IsPathRooted(cfg.PasadosFile) && !string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);   // user_config
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { Warn("No creo " + PasadosPath + ": su carpeta no existe"); return; }
            File.WriteAllText(PasadosPath, "", new UTF8Encoding(false));
            Log("INFO", "Creado el archivo de pasados vacío: " + PasadosPath);
        } catch (Exception ex) { Error("No pude crear el archivo de pasados " + PasadosPath + ": " + ex.Message); }
    }

    // ---------- Otras carpetas (solo lectura) ----------
    // Si se elige la biblioteca de Steam por arriba (D:\SteamLibrary o ...\steamapps), se baja a steamapps\common.
    static string NormalizeExtra(string dir)
    {
        string full = Path.GetFullPath(dir).TrimEnd('\\');
        foreach (var sub in new[] { @"steamapps\common", "common" }) {
            string c = Path.Combine(full, sub);
            if (Directory.Exists(c) && (sub != "common" || Path.GetFileName(full).Equals("steamapps", StringComparison.OrdinalIgnoreCase))) return c;
        }
        return full;
    }

    static bool SameOrInside(string a, string b) // a es b o está dentro de b
    {
        return (a.TrimEnd('\\') + "\\").StartsWith(b.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    static string CheckExtraFolder(string full)
    {
        string why = CheckGamesFolder(full);
        if (why != null) return why;
        // Ni repetidas ni una dentro de otra: así ninguna carpeta se recorre dos veces (sin recursividad)
        foreach (var r in new[] { Root }.Concat(ExtraRoots()))
            if (SameOrInside(full, r) || SameOrInside(r, full))
                return "Esa carpeta ya está en la lista o se solapa con otra:\n" + r;
        return null;
    }

    static IEnumerable<string> ExtraRoots()
    {
        return cfg.OtherFolders.Select(f => Path.GetFullPath(Path.Combine(AppDir, f)).TrimEnd('\\'));
    }

    static void SaveOtherFolders(IEnumerable<string> list)
    {
        string stored = cfg.Set("otrascarpetas", string.Join("|", list));
        cfg.SetIniValue(AppDir, "OtrasCarpetas", stored);
    }

    static object AddOtherFolder()
    {
        string picked = FolderPicker.Pick("Añade otra carpeta de juegos (por ejemplo la biblioteca de Steam)", null);
        if (picked == null) return new { cancelled = true };
        string full = NormalizeExtra(picked);
        lock (Lock) {
            string why = CheckExtraFolder(full);
            if (why != null) { Warn("Otra carpeta rechazada: " + full); return new { error = why.Replace("\n", " ") }; }
            SaveOtherFolders(cfg.OtherFolders.Concat(new[] { full }));
            Log("INFO", "Carpeta de juegos añadida (solo lectura): " + full);
            Scan();
            return new { folder = full, settings = Settings(), state = State() };
        }
    }

    static object RemoveOtherFolder(string dir)
    {
        var keep = cfg.OtherFolders.Where(f => !string.Equals(f.TrimEnd('\\'), (dir ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)).ToList();
        if (keep.Count == cfg.OtherFolders.Length) return new { ok = false, error = "Esa carpeta no está en la lista" };
        SaveOtherFolders(keep);
        Log("INFO", "Carpeta de juegos quitada: " + dir);
        Scan();
        return new { ok = true, settings = Settings(), state = State() };
    }

    // Biblioteca de Steam: los appmanifest_*.acf de steamapps dan el AppId y el nombre de cada carpeta de common.
    static Dictionary<string, Tuple<string, string>> SteamManifests(string root)
    {
        var map = new Dictionary<string, Tuple<string, string>>(StringComparer.OrdinalIgnoreCase);
        if (!Path.GetFileName(root).Equals("common", StringComparison.OrdinalIgnoreCase)) return map;
        string steamapps = Path.GetDirectoryName(root);
        if (!Path.GetFileName(steamapps ?? "").Equals("steamapps", StringComparison.OrdinalIgnoreCase)) return map;
        try {
            foreach (var f in Directory.GetFiles(steamapps, "appmanifest_*.acf")) {
                string t = File.ReadAllText(f, Encoding.UTF8);
                Func<string, string> val = k => { var m = Regex.Match(t, "\"" + k + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : null; };
                string id = val("appid"), dir = val("installdir"), name = val("name");
                if (id != null && dir != null) map[dir] = Tuple.Create(id, string.IsNullOrEmpty(name) ? dir : name);
            }
        } catch (Exception ex) { Warn("No pude leer los manifiestos de Steam de " + steamapps + ": " + ex.Message); }
        return map;
    }

    // Solo abre carpetas de la lista (la ruta llega de la página: no se abre cualquier cosa)
    static object OpenOtherFolder(string dir)
    {
        string p = ExtraRoots().FirstOrDefault(f => string.Equals(f, (dir ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        if (p == null || !Directory.Exists(p)) return new { ok = false, error = "La carpeta no existe" };
        Process.Start("explorer.exe", "\"" + p + "\"");
        return new { ok = true };
    }

    static string GameDir(string id)
    {
        GameEntry g;
        return Path.Combine(db.Games.TryGetValue(id, out g) && g.Root != null ? g.Root : Root, id);
    }

    static object PickGamesFolder()
    {
        string picked = FolderPicker.Pick("Elige la carpeta de tus juegos", Root);
        if (picked == null) return new { cancelled = true };
        string why = CheckGamesFolder(picked);
        if (why == null) {
            string full = Path.GetFullPath(picked).TrimEnd('\\');
            foreach (var r in ExtraRoots())
                if (SameOrInside(full, r) || SameOrInside(r, full)) { why = "Esa carpeta ya está en \"Otras carpetas\" o se solapa con una de ellas:\n" + r; break; }
        }
        if (why != null) { Warn("Carpeta de juegos rechazada: " + picked); return new { error = why.Replace("\n", " ") }; }
        lock (Lock) {
            SaveGamesFolder(picked);
            Log("INFO", "Carpeta de juegos cambiada a " + Root);
            Scan();
            return new { gamesFolder = Root, state = State() };
        }
    }

    // ---------- Ajustes desde la app ----------
    // Solo las opciones seguras de tocar desde la interfaz (puerto y sufijo quedan para el .ini).
    static readonly string[] EditableKeys = {
        "tema", "archivopasados", "almarcarpasado", "limpiarcarpetas", "archivosbasura", "pais", "idioma", "clavesteamgriddb", "particulas", "navegador", "maximizada", "mostrarpendientes"
    };

    static object Settings()
    {
        return new {
            gamesFolder = Root, otherFolders = ExtraRoots().Select(f => new { path = f, exists = Directory.Exists(f),
                steam = Path.GetFileName(f).Equals("common", StringComparison.OrdinalIgnoreCase) }).ToArray(),
            pasadosFile = cfg.PasadosFile, pasadosPath = PasadosPath, theme = cfg.Theme, onPassed = cfg.OnPassed,
            cleanFolders = cfg.CleanFolders, junkFiles = string.Join("|", cfg.JunkFiles),
            country = cfg.SteamCountry, language = cfg.SteamLanguage, particles = cfg.Particles, browser = cfg.Browser, maximized = cfg.Maximized, showWanted = cfg.ShowWanted,
            iniPath = Path.Combine(AppDir, Config.FileName), logsPath = Path.Combine(DataDir, "logs"),
            version = AppVersion + (localCommit != "" ? " · " + localCommit : ""), updates = GitExe != null
        };
    }

    static object SetSetting(string key, string value)
    {
        key = (key ?? "").ToLowerInvariant();
        if (!EditableKeys.Contains(key)) return new { ok = false, error = "Ajuste desconocido" };
        string oldCountry = cfg.SteamCountry, oldLang = cfg.SteamLanguage;
        string stored = cfg.Set(key, value);
        if (stored == null) return new { ok = false, error = key == "archivosbasura"
            ? "Por seguridad solo se admiten nombres exactos o *.url, *.txt, *.nfo, *.png, *.jpg… (se borran sin pasar por la papelera)"
            : "Valor no válido" };
        cfg.SetIniValue(AppDir, Config.IniKeys[key], stored);
        Log("INFO", "Ajuste cambiado desde la app: " + Config.IniKeys[key] + "=" + (key == "clavesteamgriddb" ? (stored == "" ? "(vacía)" : "(clave guardada)") : stored));
        // Con clave nueva de SteamGridDB, se vuelve a buscar la portada de los que no tienen
        if (key == "clavesteamgriddb" && stored != "") {
            foreach (var g in db.Games.Values) if (g.Img == null) g.ImageTried = false;
            foreach (var p in db.Passed.Values) if (p.Img == null) p.ImageTried = false;
            SaveDb();
        }

        if (key == "archivopasados") { SetRoot(cfg.GamesFolder); EnsurePasados(); }
        if (cfg.SteamCountry != oldCountry || cfg.SteamLanguage != oldLang) { // las fichas guardadas están en otro idioma/país
            try { foreach (var f in Directory.GetFiles(Path.Combine(DataDir, "info"), "*.json")) File.Delete(f); } catch { }
        }
        return new { ok = true, settings = Settings(), state = key == "archivopasados" || key == "clavesteamgriddb" || key == "mostrarpendientes" ? State() : null };
    }

    static void OpenPath(string what)
    {
        string p = what == "ini" ? Path.Combine(AppDir, Config.FileName) : what == "logs" ? Path.Combine(DataDir, "logs")
                 : what == "juegos" ? Root : what == "programa" ? AppDir : null;
        if (what == "github") { Process.Start("https://github.com/RaulSaMa/mello_games_desktop"); return; }
        if (p == null) return;
        if (what == "ini") Process.Start("notepad.exe", "\"" + p + "\"");
        else { Directory.CreateDirectory(p); Process.Start("explorer.exe", "\"" + p + "\""); }
    }

    static TcpListener TryListen()
    {
        try { var l = new TcpListener(IPAddress.Loopback, cfg.Port); l.Start(); return l; }
        catch { return null; }
    }

    // Pide a la instancia anterior que se cierre y espera a que deje libre el puerto. Nunca se fuerza el cierre
    // de ningún proceso: si no se cierra, Main avisa de que hay otra copia abierta.
    static string ReplaceOldInstance()
    {
        string how = "pedido amable";
        try {
            var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + cfg.Port + "/api/quit");
            req.Timeout = 3000;
            using (req.GetResponse()) { }
        } catch { how = "no respondía"; }

        for (int i = 0; i < 40; i++) { // hasta ~8 s
            Thread.Sleep(200);
            var probe = TryListen(); if (probe != null) { probe.Stop(); return how; }
        }
        return "no se cerró";
    }

    // Cierre pedido por otra copia: la propia página se cierra sola (consulta /api/alive cada segundo).
    // Se espera a que avise con /api/bye, o como mucho 3 s, y se sale.
    static readonly string InstanceId = Guid.NewGuid().ToString("N").Substring(0, 8);
    static volatile bool quitting;
    static readonly ManualResetEvent pageGone = new ManualResetEvent(false);

    static void QuitSoon()
    {
        quitting = true;
        new Thread(() => { pageGone.WaitOne(3000); Thread.Sleep(200); Environment.Exit(0); }).Start();
    }

    // Al cerrar la ventana, la página avisa con /api/closing. Si en 5 s no vuelve a llegar ninguna petición
    // (una recarga sí las manda), Aurora se cierra. Así no se queda en segundo plano hasta el vigilante (150 s).
    static DateTime closingAt = DateTime.MinValue;
    static void PageClosing()
    {
        closingAt = DateTime.Now;
        DateTime mark = closingAt;
        new Thread(() => {
            Thread.Sleep(5000);
            if (lastPing <= mark && !updBusy) { Log("INFO", "Ventana cerrada: salgo"); Environment.Exit(0); }
        }) { IsBackground = true }.Start();
    }

    // Perfil de Edge propio: la ventana de Aurora no se mezcla con tu Edge normal.
    static string EdgeProfile { get { return Path.Combine(DataDir, "edge-perfil"); } }

    // Aurora lo abre el usuario con un clic, así que Windows le deja poner una ventana delante; la ventana
    // la crea Edge (a veces un proceso de Edge que ya estaba abierto), que no tiene ese permiso y se quedaría
    // detrás. Con esto Aurora le cede su permiso antes de abrirla.
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);
    const int ASFW_ANY = -1;

    // Si aun así se queda detrás, en cuanto la página carga pide /api/front y Aurora trae al frente su propia
    // ventana: una ventana de Edge (clase Chrome_WidgetWin_1) titulada "Aurora". Solo una vez, al abrir.
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder s, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    static int frontDone;

    static void BringToFront()
    {
        if (cfg.Browser != "edge" || Interlocked.Exchange(ref frontDone, 1) == 1) return;
        new Thread(() => {
            for (int i = 0; i < 10; i++) {
                IntPtr found = IntPtr.Zero;
                EnumWindows((h, l) => {
                    if (!IsWindowVisible(h)) return true;
                    var t = new StringBuilder(256); var c = new StringBuilder(64);
                    GetWindowText(h, t, t.Capacity); GetClassName(h, c, c.Capacity);
                    if (t.ToString() == "Aurora" && c.ToString() == "Chrome_WidgetWin_1") { found = h; return false; }
                    return true;
                }, IntPtr.Zero);
                if (found != IntPtr.Zero) {
                    if (GetForegroundWindow() == found) return;
                    if (IsIconic(found)) ShowWindow(found, 9);   // SW_RESTORE
                    bool ok = SetForegroundWindow(found);
                    Log("INFO", "Ventana al frente" + (ok ? "" : ": Windows no lo ha permitido"));
                    return;
                }
                Thread.Sleep(300);
            }
            Warn("No encontré la ventana de Aurora para ponerla delante");
        }) { IsBackground = true }.Start();
    }

    static void OpenWindow()
    {
        try { AllowSetForegroundWindow(ASFW_ANY); } catch { }
        string url = "http://127.0.0.1:" + cfg.Port + "/";
        if (cfg.Browser == "edge") {
            try {
                Process.Start(new ProcessStartInfo("msedge",
                    "--app=" + url + " --user-data-dir=\"" + EdgeProfile + "\" --no-first-run --no-default-browser-check --hide-crash-restore-bubble" +
                    (cfg.Maximized ? " --start-maximized" : " --window-size=1500,950")) { UseShellExecute = true });
                return;
            } catch (Exception ex) { Warn("No pude abrir Edge (" + ex.Message + "), uso el navegador predeterminado"); }
        }
        try { Process.Start(url); } catch (Exception ex) { Error("No pude abrir el navegador: " + ex.Message); }
    }

    // ---------- Carpeta de datos: bin (hasta la 1.19 se llamaba _launcher) ----------
    const string DataDirName = "bin", OldDataDirName = "_launcher";
    // Pasa lo que haya en _launcher (portadas, games.json, fichas, logs, perfil de Edge) a bin, sin pisar nada.
    // Lo que no se pueda mover (por ejemplo, algo en uso) se queda donde está.
    static List<string> MigrateDataDir()
    {
        var notes = new List<string>();
        string old = Path.Combine(AppDir, OldDataDirName);
        if (!Directory.Exists(old)) return notes;
        try {
            Directory.CreateDirectory(DataDir);
            MoveInto(old, DataDir, notes);
            // index.html de _launcher es de la versión anterior: bin trae el suyo
            string oldPage = Path.Combine(old, "index.html");
            if (File.Exists(oldPage) && File.Exists(Path.Combine(DataDir, "index.html"))) try { File.Delete(oldPage); } catch { }
            if (!Directory.EnumerateFileSystemEntries(old).Any()) { Directory.Delete(old); notes.Add("Carpeta " + OldDataDirName + " pasada a " + DataDirName); }
            else notes.Add("Quedan cosas en " + OldDataDirName + " que no he podido mover a " + DataDirName + " (se puede borrar a mano)");
        } catch (Exception ex) { notes.Add("No pude pasar " + OldDataDirName + " a " + DataDirName + ": " + ex.Message); }
        return notes;
    }
    static void MoveInto(string from, string to, List<string> notes)
    {
        foreach (var f in Directory.GetFiles(from)) {
            string dest = Path.Combine(to, Path.GetFileName(f));
            if (Path.GetFileName(f).Equals("index.html", StringComparison.OrdinalIgnoreCase) || File.Exists(dest)) continue;
            try { File.Move(f, dest); } catch (Exception ex) { notes.Add("No pude mover " + f + ": " + ex.Message); }
        }
        foreach (var d in Directory.GetDirectories(from)) {
            string dest = Path.Combine(to, Path.GetFileName(d));
            if (!Directory.Exists(dest)) {
                try { Directory.Move(d, dest); continue; } catch { }   // en uso: se mueve archivo a archivo
                Directory.CreateDirectory(dest);
            }
            MoveInto(d, dest, notes);
            try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
        }
    }

    // ---------- Log: bin\logs\Aurora_<fecha>.log, uno por ejecución, se guardan 5 ----------
    static readonly object LogLock = new object();
    static string LogPath;
    const int LogsToKeep = 5;

    static void InitLog()
    {
        try {
            string dir = Path.Combine(AppDir, DataDirName, "logs");
            Directory.CreateDirectory(dir);
            LogPath = Path.Combine(dir, "Aurora_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".log");
            foreach (var old in new DirectoryInfo(dir).GetFiles("Aurora_*.log")
                         .OrderByDescending(f => f.Name).Skip(LogsToKeep - 1)
                         .Concat(new DirectoryInfo(dir).GetFiles(Config.LegacyName + "_*.log")))   // logs de antes del cambio de nombre
                try { old.Delete(); } catch { }
        } catch { }
    }

    static void Log(string level, string msg)
    {
        if (LogPath == null) return;
        try {
            lock (LogLock) {
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + msg + "\r\n", new UTF8Encoding(true)); // BOM: acentos bien en cualquier editor
            }
        } catch { }
    }
    static void Error(string msg) { Log("ERROR", msg); }
    static void Warn(string msg) { Log("AVISO", msg); }

    static void Fatal(string msg)
    {
        Log("FATAL", msg.Replace("\n", " "));
        System.Windows.Forms.MessageBox.Show(msg, "Aurora", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
    }

    // ---------- HTTP ----------
    static void Handle(TcpClient client)
    {
        using (client)
        using (var stream = client.GetStream()) {
            try {
                client.ReceiveTimeout = 5000;   // conexiones abiertas que nunca mandan nada (precargas de Edge)
                var reader = new StreamReader(stream, Encoding.ASCII);
                string requestLine = reader.ReadLine();
                if (string.IsNullOrEmpty(requestLine)) return;
                string line, host = "", fetchSite = "", origin = "";
                while (!string.IsNullOrEmpty(line = reader.ReadLine())) {
                    int c = line.IndexOf(':'); if (c <= 0) continue;
                    string hk = line.Substring(0, c).Trim().ToLowerInvariant(), hv = line.Substring(c + 1).Trim();
                    if (hk == "host") host = hv.ToLowerInvariant();
                    else if (hk == "sec-fetch-site") fetchSite = hv.ToLowerInvariant();
                    else if (hk == "origin") origin = hv.ToLowerInvariant();
                }
                // Solo la propia ventana de Aurora: una web cualquiera abierta en el navegador no puede usar la API
                // (borrar juegos, cambiar ajustes…). Host distinto = DNS rebinding; cross-site/otro Origin = CSRF.
                string self1 = "127.0.0.1:" + cfg.Port, self2 = "localhost:" + cfg.Port;
                bool hostOk = host == self1 || host == self2;
                bool originOk = origin == "" || origin == "http://" + self1 || origin == "http://" + self2;
                if (!hostOk || fetchSite == "cross-site" || fetchSite == "same-site" || !originOk) {
                    Warn("Petición rechazada (no viene de la ventana de Aurora): Host=" + host + " Sec-Fetch-Site=" + fetchSite + " Origin=" + origin);
                    Send(stream, 403, "text/plain", Encoding.UTF8.GetBytes("403"));
                    return;
                }

                var parts = requestLine.Split(' ');
                string method = parts[0], target = parts.Length > 1 ? parts[1] : "/";
                string path = target, query = "";
                int q = target.IndexOf('?');
                if (q >= 0) { path = target.Substring(0, q); query = target.Substring(q + 1); }
                var args = ParseQuery(query);
                lastPing = DateTime.Now;

                if (path == "/" || path == "/index.html") { SendFile(stream, Path.Combine(DataDir, "index.html"), "text/html; charset=utf-8"); return; }
                if (path.StartsWith("/img/")) {
                    string file = Path.GetFileName(Uri.UnescapeDataString(path.Substring(5)));
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    SendFile(stream, Path.Combine(ImgDir, file), ext == ".png" ? "image/png" : ext == ".webp" ? "image/webp" : ext == ".gif" ? "image/gif" : "image/jpeg"); return;
                }
                object result;
                if (path.StartsWith("/api/update")) { // git tarda: fuera del candado
                    if (path == "/api/update/check") CheckUpdates();
                    result = path == "/api/update/pull" ? UpdatePull() : path == "/api/update/build" ? UpdateBuild() : UpdateInfo();
                    Send(stream, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Json.Serialize(result)));
                    return;
                }
                if (path == "/api/suggest") { // red: fuera del candado
                    result = SteamSuggest(Arg(args, "term"));
                    Send(stream, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Json.Serialize(result)));
                    return;
                }
                if (path == "/api/pickfolder" || path == "/api/customimage" || path == "/api/addfolder") { // el diálogo puede tardar: fuera del candado
                    result = path == "/api/pickfolder" ? PickGamesFolder() : path == "/api/addfolder" ? AddOtherFolder()
                           : CustomImage(Arg(args, "id"), Arg(args, "passed") == "1");
                    Send(stream, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Json.Serialize(result)));
                    return;
                }
                if (path == "/api/quit") {
                    Log("INFO", "Se ha abierto otra copia del programa: cierro esta");
                    Send(stream, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    QuitSoon();
                    return;
                }
                if (path == "/api/alive" || path == "/api/bye" || path == "/api/closing" || path == "/api/ping" || path == "/api/log") { // sin candado: nunca esperan
                    if (path == "/api/alive") result = new { id = InstanceId, quit = quitting };
                    else {
                        if (path == "/api/bye") pageGone.Set();
                        if (path == "/api/closing") PageClosing();
                        if (path == "/api/log") Log(Arg(args, "level") == "error" ? "ERROR-WEB" : "AVISO-WEB", Arg(args, "msg"));
                        result = new { ok = true };
                    }
                    Send(stream, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Json.Serialize(result)));
                    return;
                }
                if (path == "/api/info") { // red fuera del candado para no bloquear la interfaz
                    string appId; lock (Lock) { appId = AppIdFor(Arg(args, "id"), Arg(args, "passed") == "1"); }
                    result = Info(appId);
                    Send(stream, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Json.Serialize(result)));
                    return;
                }
                lock (Lock) {
                    switch (path) {
                        case "/api/playing": result = new { playing = Playing() }; break;
                        case "/api/folder": result = OpenFolder(Arg(args, "id")); break;
                        case "/api/steam": result = OpenSteam(AppIdFor(Arg(args, "id"), Arg(args, "passed") == "1")); break;
                        case "/api/state": result = State(); break;
                        case "/api/config": result = new { theme = cfg.Theme, particles = cfg.Particles, onPassed = cfg.OnPassed, showWanted = cfg.ShowWanted, gamesFolder = Root }; break;
                        case "/api/front": BringToFront(); result = new { ok = true }; break;
                        case "/api/settings": result = Settings(); break;
                        case "/api/setsetting": result = SetSetting(Arg(args, "key"), Arg(args, "value")); break;
                        case "/api/open": OpenPath(Arg(args, "what")); result = new { ok = true }; break;
                        case "/api/removefolder": result = RemoveOtherFolder(Arg(args, "path")); break;
                        case "/api/openfolderpath": result = OpenOtherFolder(Arg(args, "path")); break;
                        case "/api/reload": Scan(); result = State(); break;
                        case "/api/launch": result = Launch(Arg(args, "id")); break;
                        case "/api/done": result = MarkDone(Arg(args, "id")); break;
                        case "/api/rename": result = Arg(args, "list") == "w" ? RenameWanted(Arg(args, "id"), Arg(args, "title"))
                                                   : RenameGame(Arg(args, "id"), Arg(args, "passed") == "1", Arg(args, "title")); break;
                        case "/api/addwanted": result = AddWanted(Arg(args, "title"), Arg(args, "appid")); break;
                        case "/api/removewanted": result = RemoveWanted(Arg(args, "title")); break;
                        case "/api/wanteddone": result = WantedDone(Arg(args, "title")); break;
                        case "/api/passedtowanted": result = PassedToWanted(Arg(args, "title")); break;
                        case "/api/removepassed": result = RemovePassed(Arg(args, "title")); break;
                        case "/api/reorder": result = Reorder(Arg(args, "list"), Arg(args, "id"), Arg(args, "before"), Arg(args, "from")); break;
                        case "/api/resetorder": result = ResetOrder(); break;
                        case "/api/addpassed": result = AddPassed(Arg(args, "title"), Arg(args, "appid")); break;
                        case "/api/setappid": result = SetAppId(Arg(args, "id"), Arg(args, "passed") == "1", Arg(args, "appid")); break;
                        case "/api/image": result = FetchImage(Arg(args, "id"), Arg(args, "passed") == "1", Arg(args, "force") == "1"); break;
                        default: Send(stream, 404, "text/plain", Encoding.UTF8.GetBytes("404")); return;
                    }
                }
                Send(stream, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Json.Serialize(result)));
            }
            catch (Exception ex) {
                Error("Petición fallida: " + ex.GetType().Name + ": " + ex.Message + " | " + (ex.StackTrace ?? "").Trim().Split('\n').FirstOrDefault());
                try { Send(stream, 500, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Json.Serialize(new { error = ex.Message }))); } catch { }
            }
        }
    }

    static string Arg(Dictionary<string, string> a, string k) { string v; return a.TryGetValue(k, out v) ? v : ""; }

    static Dictionary<string, string> ParseQuery(string q)
    {
        var d = new Dictionary<string, string>();
        foreach (var kv in q.Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries)) {
            int i = kv.IndexOf('=');
            string k = i < 0 ? kv : kv.Substring(0, i), v = i < 0 ? "" : kv.Substring(i + 1);
            d[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
        }
        return d;
    }

    static void SendFile(Stream s, string file, string type)
    {
        if (!File.Exists(file)) { Send(s, 404, "text/plain", Encoding.UTF8.GetBytes("404")); return; }
        Send(s, 200, type, File.ReadAllBytes(file));
    }

    static void Send(Stream s, int code, string type, byte[] body)
    {
        string head = "HTTP/1.1 " + code + (code == 200 ? " OK" : " Error") + "\r\nContent-Type: " + type +
                      "\r\nContent-Length: " + body.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        var h = Encoding.ASCII.GetBytes(head);
        s.Write(h, 0, h.Length); s.Write(body, 0, body.Length); s.Flush();
    }

    // ---------- Datos ----------
    static void LoadDb()
    {
        db = new Db { Games = new Dictionary<string, GameEntry>(), Passed = new Dictionary<string, PassedEntry>() };
        if (File.Exists(DbPath)) {
            try { db = Json.Deserialize<Db>(File.ReadAllText(DbPath, Encoding.UTF8)) ?? new Db(); }
            catch (Exception ex) {
                // No se pierde: se aparta como games.json.bad y se empieza de cero (las portadas siguen en img\)
                string bad = DbPath + ".bad";
                try { if (File.Exists(bad)) File.Delete(bad); File.Move(DbPath, bad); } catch { }
                Error("games.json estaba dañado (" + ex.Message + "): lo guardo como games.json.bad y empiezo de cero");
                db = new Db();
            }
        }
        if (db.Games == null) db.Games = new Dictionary<string, GameEntry>();
        if (db.Passed == null) db.Passed = new Dictionary<string, PassedEntry>();
    }

    static void SaveDb()
    {
        // Se escribe aparte y luego se cambia de golpe: un corte de luz a mitad no deja el archivo a medias
        string json = Json.Serialize(db), tmp = DbPath + ".tmp";
        File.WriteAllText(tmp, PrettyJson(json), new UTF8Encoding(false));
        if (File.Exists(DbPath)) File.Replace(tmp, DbPath, null); else File.Move(tmp, DbPath);
    }

    static List<string> ReadPasados()
    {
        if (!File.Exists(PasadosPath)) return new List<string>();
        return File.ReadAllLines(PasadosPath, Encoding.UTF8).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
    }

    static void AppendPasado(string title)
    {
        string text = File.Exists(PasadosPath) ? File.ReadAllText(PasadosPath, Encoding.UTF8) : "";
        string prefix = text.Length > 0 && !text.EndsWith("\n") ? "\r\n" : "";
        File.AppendAllText(PasadosPath, prefix + title + "\r\n", new UTF8Encoding(false));
    }

    // ---------- Pendientes: juegos que quieres jugar (Pendientes.txt, un título por línea) ----------
    // Sus portadas, tienda y fichas se guardan como las de los pasados (db.Passed, por título), así que al
    // pasar de una lista a otra se conservan.
    static List<string> ReadWanted()
    {
        if (!File.Exists(WantedPath)) return new List<string>();
        return File.ReadAllLines(WantedPath, Encoding.UTF8).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
    }
    static void AppendLineTo(string path, string title)
    {
        string text = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
        string prefix = text.Length > 0 && !text.EndsWith("\n") ? "\r\n" : "";
        File.AppendAllText(path, prefix + title + "\r\n", new UTF8Encoding(false));
    }
    // Quita (o cambia por "replace") las líneas de "title"; devuelve cuántas había
    static int EditLines(string path, string title, string replace)
    {
        if (!File.Exists(path)) return 0;
        var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
        int n = lines.Count(l => l.Trim().Length > 0 && SameTitle(l.Trim(), title));
        if (n == 0) return 0;
        lines = replace == null ? lines.Where(l => !(l.Trim().Length > 0 && SameTitle(l.Trim(), title))).ToList()
                                : lines.Select(l => l.Trim().Length > 0 && SameTitle(l.Trim(), title) ? replace : l).ToList();
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
        return n;
    }
    // Los datos guardados de un título (portada, tienda) se borran solo si ya no está en ninguna lista
    static void ForgetIfUnused(string title)
    {
        if (!ReadPasados().Any(t => SameTitle(t, title)) && !ReadWanted().Any(t => SameTitle(t, title))) db.Passed.Remove(Norm(title));
    }

    static object AddWanted(string title, string appId)
    {
        title = Regex.Replace(title ?? "", @"\s+", " ").Trim();
        if (title.Length == 0) return new { ok = false, error = "Escribe el nombre del juego" };
        if (title.Length > 120) return new { ok = false, error = "Nombre demasiado largo" };
        if (!string.IsNullOrEmpty(appId) && !Regex.IsMatch(appId, @"^\d{1,10}$") && !IsGog(appId) && !IsEpic(appId)) appId = null;
        if (ReadWanted().Any(t => SameTitle(t, title))) return new { ok = false, error = "\"" + title + "\" ya está en pendientes" };
        try {
            AppendLineTo(WantedPath, title);
            // Un juego está en Pendientes o en Pasados, nunca en los dos: si estaba pasado, sale de pasados
            if (EditLines(PasadosPath, title, null) > 0) Log("INFO", "\"" + title + "\" sale de pasados: vuelve a pendientes");
        }
        catch (Exception ex) { return new { ok = false, error = "No pude guardar: " + ex.Message }; }
        PassedEntry p;
        if (!db.Passed.TryGetValue(Norm(title), out p)) db.Passed[Norm(title)] = new PassedEntry { AppId = string.IsNullOrEmpty(appId) ? null : appId };
        else if (!string.IsNullOrEmpty(appId) && p.AppId != appId) { p.AppId = appId; p.Img = null; p.ImageTried = false; }
        SaveDb();
        Log("INFO", "Añadido a pendientes: " + title + (string.IsNullOrEmpty(appId) ? "" : " (" + StoreLabel(appId) + " " + appId + ")"));
        return new { ok = true, title, state = State() };
    }

    static object RemoveWanted(string title)
    {
        int n;
        try { n = EditLines(WantedPath, title, null); }
        catch (Exception ex) { return new { ok = false, error = "No pude guardar: " + ex.Message }; }
        if (n == 0) return new { ok = false, error = "\"" + title + "\" no está en pendientes" };
        ForgetIfUnused(title);
        SaveDb();
        Log("INFO", "Quitado de pendientes: " + title);
        return new { ok = true, state = State() };
    }

    // Pendiente → Pasado (te lo has pasado sin tenerlo instalado aquí)
    static object WantedDone(string title)
    {
        if (!ReadWanted().Any(t => SameTitle(t, title))) return new { ok = false, error = "\"" + title + "\" no está en pendientes" };
        try {
            if (!ReadPasados().Any(t => SameTitle(t, title))) AppendPasado(title);
            EditLines(WantedPath, title, null);
        } catch (Exception ex) { return new { ok = false, error = "No pude guardar: " + ex.Message }; }
        SaveDb();
        Log("INFO", "Pendiente pasado: " + title);
        return new { ok = true, state = State() };
    }

    // Pasado → Pendiente (quieres volver a jugarlo y su carpeta ya no está)
    static object PassedToWanted(string title)
    {
        if (!ReadPasados().Any(t => SameTitle(t, title))) return new { ok = false, error = "\"" + title + "\" no está en pasados" };
        try {
            if (!ReadWanted().Any(t => SameTitle(t, title))) AppendLineTo(WantedPath, title);
            EditLines(PasadosPath, title, null);
        } catch (Exception ex) { return new { ok = false, error = "No pude guardar: " + ex.Message }; }
        SaveDb();
        Log("INFO", "Pasado devuelto a pendientes: " + title);
        return new { ok = true, state = State() };
    }

    // ⋯ → Quitar de pasados: lo borra de Pasados.txt (y su portada guardada). Si su carpeta sigue ahí, vuelve a pendientes.
    static object RemovePassed(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return new { ok = false, error = "Falta el juego" };
        if (!File.Exists(PasadosPath)) return new { ok = false, error = "No encuentro el archivo de pasados" };
        var lines = File.ReadAllLines(PasadosPath, Encoding.UTF8).ToList();
        int before = lines.Count;
        lines.RemoveAll(l => l.Trim().Length > 0 && SameTitle(l.Trim(), title));
        if (lines.Count == before) return new { ok = false, error = "\"" + title + "\" no está en pasados" };
        try { File.WriteAllLines(PasadosPath, lines, new UTF8Encoding(false)); }
        catch (Exception ex) { Error("Quitar de pasados \"" + title + "\": no pude escribir " + PasadosPath + ": " + ex.Message); return new { ok = false, error = "No pude guardar: " + ex.Message }; }
        ForgetIfUnused(title);
        SaveDb();
        bool back = db.Games.Any(kv => Norm(kv.Key) == Norm(title) || Norm(kv.Value.Title) == Norm(title));
        Log("INFO", "Quitado de pasados: " + title + (back ? " (su carpeta sigue: vuelve a pendientes)" : ""));
        return new { ok = true, back, state = State() };
    }

    // ⋯ → Cambiar el nombre. Pendiente: se guarda como nombre propio (ya no lo cambian las tiendas).
    // Pasado: se cambia su línea en Pasados.txt, y también el nombre del juego de la biblioteca que lo tenga.
    static object RenameWanted(string id, string title)
    {
        title = Regex.Replace(title ?? "", @"\s+", " ").Trim();
        if (title.Length == 0) return new { ok = false, error = "Escribe el nombre" };
        if (title.Length > 120) return new { ok = false, error = "Nombre demasiado largo" };
        var wanted = ReadWanted();
        if (!wanted.Any(t => SameTitle(t, id))) return new { ok = false, error = "\"" + id + "\" no está en pendientes" };
        if (!SameTitle(id, title) && wanted.Any(t => SameTitle(t, title))) return new { ok = false, error = "Ya hay un pendiente con ese nombre" };
        try { EditLines(WantedPath, id, title); }
        catch (Exception ex) { return new { ok = false, error = "No pude guardar: " + ex.Message }; }
        PassedEntry p;
        if (db.Passed.TryGetValue(Norm(id), out p) && !db.Passed.ContainsKey(Norm(title))) db.Passed[Norm(title)] = p;
        ForgetIfUnused(id);
        SaveDb();
        Log("INFO", "Pendiente renombrado a mano: \"" + id + "\" → \"" + title + "\"");
        return new { ok = true, id = title, state = State() };
    }

    static object RenameGame(string id, bool passed, string title)
    {
        title = Regex.Replace(title ?? "", @"\s+", " ").Trim();
        if (title.Length == 0) return new { ok = false, error = "Escribe el nombre" };
        if (title.Length > 120) return new { ok = false, error = "Nombre demasiado largo" };
        var pasados = ReadPasados();
        if (!passed) {
            GameEntry g; if (!db.Games.TryGetValue(id ?? "", out g)) return new { ok = false, error = "Juego desconocido" };
            if (pasados.Any(t => SameTitle(t, title))) return new { ok = false, error = "Ya hay un juego pasado con ese nombre" };
            Log("INFO", "[" + id + "] Nombre cambiado a mano: \"" + g.Title + "\" → \"" + title + "\"");
            g.Title = title; g.CustomTitle = true;
            SaveDb();
            return new { ok = true, id, state = State() };
        }
        if (!pasados.Any(t => SameTitle(t, id))) return new { ok = false, error = "\"" + id + "\" no está en pasados" };
        if (!SameTitle(id, title) && pasados.Any(t => SameTitle(t, title))) return new { ok = false, error = "Ya hay un juego pasado con ese nombre" };
        var lines = File.ReadAllLines(PasadosPath, Encoding.UTF8).Select(l => l.Trim().Length > 0 && SameTitle(l.Trim(), id) ? title : l).ToList();
        try { File.WriteAllLines(PasadosPath, lines, new UTF8Encoding(false)); }
        catch (Exception ex) { return new { ok = false, error = "No pude guardar: " + ex.Message }; }
        PassedEntry p;
        if (db.Passed.TryGetValue(Norm(id), out p)) { db.Passed.Remove(Norm(id)); db.Passed[Norm(title)] = p; }
        foreach (var g in db.Games.Values.Where(x => Norm(x.Title) == Norm(id))) { g.Title = title; g.CustomTitle = true; }   // sigue contando como pasado
        SaveDb();
        Log("INFO", "Pasado renombrado a mano: \"" + id + "\" → \"" + title + "\"");
        return new { ok = true, id = title, state = State() };
    }

    static bool SameTitle(string a, string b)
    {
        string na = Norm(a), nb = Norm(b);
        return na != "" ? na == nb : string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    }

    // Añadir a mano un juego pasado (botón ◇+ de la sección Pasados).
    static object AddPassed(string title, string appId)
    {
        title = Regex.Replace(title ?? "", @"[\r\n\t]+", " ").Trim();
        if (title.Length == 0) return new { ok = false, error = "Escribe el nombre del juego" };
        if (title.Length > 120) return new { ok = false, error = "Nombre demasiado largo" };
        if (!string.IsNullOrEmpty(appId) && !Regex.IsMatch(appId, @"^\d{1,10}$") && !IsGog(appId) && !IsEpic(appId)) appId = null;
        if (ReadPasados().Any(t => SameTitle(t, title))) return new { ok = false, error = "\"" + title + "\" ya está en pasados" };

        AppendPasado(title);
        // Un juego está en Pendientes o en Pasados, nunca en los dos: si estaba en pendientes, sale de ahí
        try { if (EditLines(WantedPath, title, null) > 0) Log("INFO", "\"" + title + "\" sale de pendientes: ya está en pasados"); } catch { }
        // Si se eligió de las sugerencias, ya sabemos su tienda: portada y ficha exactas (si ya tenía datos, se conservan)
        PassedEntry old;
        if (!db.Passed.TryGetValue(Norm(title), out old) || (!string.IsNullOrEmpty(appId) && old.AppId != appId))
            db.Passed[Norm(title)] = new PassedEntry { AppId = string.IsNullOrEmpty(appId) ? null : appId, ImageTried = false };
        SaveDb();
        Log("INFO", "Añadido a pasados a mano: " + title + (string.IsNullOrEmpty(appId) ? "" : " (AppID " + appId + ")"));
        return new { ok = true, title, state = State() };
    }

    // Sugerencias para el buscador del botón ◇+ y para Corregir: primero Steam, luego lo de GOG que no esté en Steam.
    class Suggestion { public string id, name, img, store; }
    static object SteamSuggest(string term)
    {
        term = (term ?? "").Trim();
        if (term.Length < 2) return new { items = new object[0] };
        var list = new List<Suggestion>();
        try {
            var res = GetJson("https://store.steampowered.com/api/storesearch/?cc=" + cfg.SteamCountry + "&l=english&term=" + Uri.EscapeDataString(term));
            var items = res.ContainsKey("items") ? res["items"] as object[] : null;
            list.AddRange((items ?? new object[0]).Cast<Dictionary<string, object>>()
                .Where(i => !Regex.IsMatch((string)i["name"], @"\b(Soundtrack|OST|Supporter)\b", RegexOptions.IgnoreCase))
                .Take(6).Select(i => new Suggestion { id = Convert.ToString(i["id"]), name = i["name"] as string, img = i.ContainsKey("tiny_image") ? i["tiny_image"] as string : null, store = "steam" }));
        } catch (Exception ex) { Warn("Sugerencias de Steam para \"" + term + "\": " + ex.Message); }
        try {
            foreach (var p in GogSearch(term, 6)) {
                string name = Str(p, "title");
                if (name == null || Regex.IsMatch(name, @"\b(Soundtrack|OST|Artbook)\b", RegexOptions.IgnoreCase)) continue;
                if (list.Any(s => s.store == "steam" && Norm(s.name) == Norm(name))) continue;   // ya está en Steam
                list.Add(new Suggestion { id = "gog:" + Str(p, "id"), name = name, img = Str(p, "coverHorizontal"), store = "gog" });
                if (list.Count(s => s.store == "gog") >= 4) break;
            }
        } catch (Exception ex) { Warn("Sugerencias de GOG para \"" + term + "\": " + ex.Message); }
        try {
            int n = 0;
            foreach (var o in EpicSearch(term, 8)) {
                string name = Str(o, "title");
                if (name == null || list.Any(s => Norm(s.name) == Norm(name))) continue;   // ya está en Steam o GOG
                list.Add(new Suggestion { id = "epic:" + Str(o, "id").ToLowerInvariant(), name = name,
                    img = EpicKeyImage(o, "OfferImageWide", "DieselStoreFrontWide", "Thumbnail"), store = "epic" });
                if (++n >= 3) break;
            }
        } catch (Exception ex) { Warn("Sugerencias de Epic para \"" + term + "\": " + ex.Message); }
        var pasados = ReadPasados();
        return new { items = list.Select(i => new { i.id, i.name, i.img, i.store, passed = pasados.Any(t => SameTitle(t, i.name)) }).ToArray() };
    }

    static string Norm(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", ""); }

    static bool IsPassed(string folder, GameEntry g, HashSet<string> pasados)
    {
        return pasados.Contains(Norm(folder)) || pasados.Contains(Norm(g.Title));
    }

    // ---------- Escaneo ----------
    // Carpetas propias del programa: nunca son juegos.
    static readonly string[] ProgramDirs = { "src", "docs", "tools", DataDirName, OldDataDirName, UserDirName };

    // Protección contra "recursividad": el propio programa (o una copia suya) dentro de la carpeta de juegos
    // no se lista, no se limpia y por tanto nunca se puede lanzar ni mandar a la papelera como "pasado".
    static bool IsProgramFolder(string dir)
    {
        string full = Path.GetFullPath(dir).TrimEnd('\\') + "\\", app = AppDir.TrimEnd('\\') + "\\";
        if (app.StartsWith(full, StringComparison.OrdinalIgnoreCase)) return true;            // es la carpeta del programa o la contiene
        return File.Exists(Path.Combine(dir, "Aurora.exe"))                       // otra copia del programa
            || File.Exists(Path.Combine(dir, "src", "Aurora.cs"))
            || File.Exists(Path.Combine(dir, Config.LegacyName + ".exe"))         // o una de antes del cambio de nombre
            || File.Exists(Path.Combine(dir, "src", Config.LegacyName + ".cs"));
    }

    // Recorre la carpeta principal y luego las demás. Siempre un solo nivel: cada subcarpeta directa es un juego.
    static void Scan()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unread = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // carpetas que no se pudieron leer ("" = la principal)
        if (!ScanRoot(Root, true, seen)) unread.Add("");
        foreach (var extra in ExtraRoots()) {
            if (!Directory.Exists(extra)) {
                if (!skippedLogged.Contains(extra)) { skippedLogged.Add(extra); Warn("Otra carpeta de juegos no encontrada (¿disco desconectado?): " + extra); }
                unread.Add(extra);
                continue;
            }
            if (SameOrInside(extra, Root) || SameOrInside(Root, extra)) {
                if (!skippedLogged.Contains(extra)) { skippedLogged.Add(extra); Warn("Ignoro " + extra + ": se solapa con la carpeta principal"); }
                continue;
            }
            ScanRoot(extra, false, seen);
        }
        // Fuera lo que ya no existe o ya no cuenta como juego (p. ej. una carpeta que resultó ser el programa)
        // (los de una carpeta que no se ha podido leer se conservan: volverán con su portada y su nombre)
        foreach (var k in db.Games.Keys.ToList())
            if (!seen.Contains(k) && !unread.Contains(db.Games[k].Root ?? "")) { db.Games.Remove(k); exeNamesCache.Remove(k); }
        SaveDb();
    }

    // Carpetas de Steam que no son juegos
    static readonly string[] SteamNonGames = { "steamworks shared", "steamvr", "steam controller configs", "steam linux runtime", "proton" };

    // principal = la carpeta de juegos de siempre (se limpia según el .ini); las demás solo se leen.
    static bool ScanRoot(string root, bool principal, HashSet<string> seen)
    {
        string[] dirs;
        try { dirs = Directory.GetDirectories(root); }
        catch (Exception ex) { Error("No puedo leer la carpeta de juegos " + root + ": " + ex.Message); return false; }
        var steam = principal ? new Dictionary<string, Tuple<string, string>>() : SteamManifests(root);
        bool isSteamLib = steam.Count > 0;
        foreach (var dir in dirs) {
            string name = Path.GetFileName(dir);
            if (name.StartsWith("_") || name.StartsWith(".")) continue;
            if (!principal) {
                string low = name.ToLowerInvariant();
                if (SteamNonGames.Any(s => low.StartsWith(s))) continue;
                if (isSteamLib && !steam.ContainsKey(name)) continue;   // restos de juegos desinstalados
                if (seen.Contains(name)) {
                    if (!skippedLogged.Contains(dir)) { skippedLogged.Add(dir); Warn("[" + name + "] Ignorada en " + root + ": ya hay un juego con ese nombre en otra carpeta"); }
                    continue;
                }
                if (IsProgramFolder(dir)) continue;
                Tuple<string, string> man; steam.TryGetValue(name, out man);
                GameEntry e;
                if (!db.Games.TryGetValue(name, out e)) {
                    e = new GameEntry { Title = man != null ? man.Item2 : PrettyName(name) }; db.Games[name] = e;
                    Log("INFO", "Juego nuevo: " + name + " (en " + root + (man != null ? ", Steam " + man.Item1 : "") + ")");
                }
                if (!string.Equals(e.Root, root, StringComparison.OrdinalIgnoreCase)) { e.Root = root; e.Exe = null; exeNamesCache.Remove(name); }
                e.Steam = man != null;
                if (man != null && string.IsNullOrEmpty(e.AppId)) e.AppId = man.Item1;
                if (string.IsNullOrEmpty(e.Exe) || !File.Exists(Path.Combine(dir, e.Exe))) {
                    e.Exe = DetectExe(dir);
                    if (e.Exe == null && !e.Steam) Error("[" + name + "] No encuentro ningún .exe jugable en la carpeta (hasta 3 niveles)");
                }
                if (string.IsNullOrEmpty(e.AppId)) e.AppId = FindLocalAppId(dir);
                seen.Add(name);
                continue;
            }
            if (ProgramDirs.Contains(name.ToLowerInvariant()) && string.Equals(Root.TrimEnd('\\'), AppDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
            if (IsProgramFolder(dir)) {
                if (!skippedLogged.Contains(dir)) { skippedLogged.Add(dir); Log("INFO", "[" + name + "] Ignorada: es la carpeta de Aurora (o una copia)"); }
                continue;
            }

            string clean = name;
            if (cfg.CleanFolders) {
                Flatten(dir, name);
                foreach (var junk in cfg.JunkFiles) {
                    if (!Config.SafeJunk(junk)) { Warn("ArchivosBasura: ignoro \"" + junk + "\", podría borrar archivos del juego"); continue; }
                    try {
                        foreach (var f in Directory.GetFiles(dir, Path.GetFileName(junk), SearchOption.TopDirectoryOnly)) {
                            File.Delete(f);
                            Log("INFO", "[" + name + "] Borrado archivo basura: " + Path.GetFileName(f));
                        }
                    } catch (Exception ex) { Warn("[" + name + "] No pude borrar " + junk + ": " + ex.Message); }
                }
                try { if (cfg.FolderSuffix != "") clean = Regex.Replace(name, cfg.FolderSuffix, "", RegexOptions.IgnoreCase).Trim(); }
                catch (Exception ex) { Error("SufijoCarpeta no es una expresión regular válida: " + ex.Message); }
                if (clean != name && Directory.Exists(Path.Combine(Root, clean)))
                    Warn("[" + name + "] No la renombro a \"" + clean + "\": ya existe una carpeta con ese nombre");
            }
            if (clean != name && clean.Length > 0 && !Directory.Exists(Path.Combine(Root, clean))) {
                try {
                    Directory.Move(dir, Path.Combine(Root, clean));
                    if (db.Games.ContainsKey(name)) { db.Games[clean] = db.Games[name]; db.Games.Remove(name); }
                    Log("INFO", "[" + name + "] Carpeta renombrada a \"" + clean + "\"");
                    name = clean;
                } catch (Exception ex) { Warn("[" + name + "] No pude renombrar la carpeta a \"" + clean + "\": " + ex.Message); }
            }

            GameEntry g;
            if (!db.Games.TryGetValue(name, out g)) { g = new GameEntry { Title = PrettyName(name) }; db.Games[name] = g; Log("INFO", "Juego nuevo: " + name + (g.Title != name ? " (como \"" + g.Title + "\")" : "")); }
            else if (g.Img == null && g.Title == name) g.Title = PrettyName(name);   // los de antes, sin portada: también con el nombre limpio
            if (g.Root != null) { g.Root = null; g.Exe = null; g.Steam = false; exeNamesCache.Remove(name); } // estaba en otra carpeta
            string gameDir = Path.Combine(Root, name);
            if (string.IsNullOrEmpty(g.Exe) || !File.Exists(Path.Combine(gameDir, g.Exe))) {
                g.Exe = DetectExe(gameDir);
                if (g.Exe == null) Error("[" + name + "] No encuentro ningún .exe jugable en la carpeta (hasta 3 niveles)");
            }
            if (string.IsNullOrEmpty(g.AppId)) g.AppId = FindLocalAppId(gameDir);
            seen.Add(name);
        }
        return true;
    }
    static readonly HashSet<string> skippedLogged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    // Si la carpeta solo contiene una subcarpeta (típico al descomprimir), sube su contenido un nivel.
    static void Flatten(string dir, string name)
    {
        try {
            if (Directory.GetFiles(dir).Length > 0) return;
            var subs = Directory.GetDirectories(dir);
            if (subs.Length != 1) return;
            string tmp = Path.Combine(dir, "__aurora_tmp");
            Directory.Move(subs[0], tmp); // por si dentro hay algo con el mismo nombre que la subcarpeta
            foreach (var d in Directory.GetDirectories(tmp)) Directory.Move(d, Path.Combine(dir, Path.GetFileName(d)));
            foreach (var f in Directory.GetFiles(tmp)) File.Move(f, Path.Combine(dir, Path.GetFileName(f)));
            Directory.Delete(tmp);
            Log("INFO", "[" + name + "] Sacado el contenido de la subcarpeta \"" + Path.GetFileName(subs[0]) + "\"");
        } catch (Exception ex) { Error("[" + name + "] No pude sacar el juego de su subcarpeta: " + ex.Message); }
    }

    static string DetectExe(string gameDir)
    {
        string loader = Path.Combine(gameDir, "steamclient_loader_x64.exe");
        if (File.Exists(Path.Combine(gameDir, "ColdClientLoader.ini")) && File.Exists(loader)) return "steamclient_loader_x64.exe";

        string folderNorm = Norm(Path.GetFileName(gameDir));
        var found = new List<Tuple<int, FileInfo>>();
        var queue = new Queue<Tuple<string, int>>();
        queue.Enqueue(Tuple.Create(gameDir, 0));
        while (queue.Count > 0) {
            var cur = queue.Dequeue();
            try {
                foreach (var f in Directory.GetFiles(cur.Item1, "*.exe")) {
                    string n = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                    if (!ExeBlacklist.Any(b => n.Contains(b))) found.Add(Tuple.Create(cur.Item2, new FileInfo(f)));
                }
                if (cur.Item2 < 3)
                    foreach (var d in Directory.GetDirectories(cur.Item1)) {
                        string dn = Path.GetFileName(d).ToLowerInvariant();
                        if (DirBlacklist.Contains(dn) || dn.EndsWith("_data")) continue;
                        queue.Enqueue(Tuple.Create(d, cur.Item2 + 1));
                    }
            } catch { }
        }
        if (found.Count == 0) return null;
        var best = found
            .OrderBy(t => t.Item1)
            .ThenByDescending(t => {
                string n = Norm(Path.GetFileNameWithoutExtension(t.Item2.Name));
                return n.Length > 0 && (folderNorm.Contains(n) || n.Contains(folderNorm)) ? 1 : 0;
            })
            .ThenByDescending(t => t.Item2.Length)
            .First().Item2;
        return best.FullName.Substring(gameDir.Length + 1);
    }

    static string FindLocalAppId(string gameDir)
    {
        try {
            foreach (var f in Directory.GetFiles(gameDir, "steam_appid.txt", SearchOption.AllDirectories)) {
                var m = Regex.Match(File.ReadAllText(f), @"\d+");
                if (m.Success) return m.Value;
            }
        } catch { }
        return null;
    }

    // ---------- Estado ----------
    static object State()
    {
        var pasados = ReadPasados();
        var set = new HashSet<string>(pasados.Select(Norm));
        var pending = SortedInstalled(set)
            .Select(kv => new {
                id = kv.Key, title = kv.Value.Title,
                img = ImgUrl(kv.Value.Img), tried = kv.Value.ImageTried, hasExe = kv.Value.Exe != null || kv.Value.Steam,
                lastPlayed = kv.Value.LastPlayed
            }).ToList();
        // Pasados cuya carpeta sigue en la biblioteca (nombre normalizado → carpeta): pueden volver a pendientes
        var kept = new Dictionary<string, string>();
        foreach (var kv in db.Games.Where(kv => IsPassed(kv.Key, kv.Value, set))) { kept[Norm(kv.Key)] = kv.Key; kept[Norm(kv.Value.Title)] = kv.Key; }
        var passed = Enumerable.Reverse(pasados).Select(t => {
            PassedEntry p; db.Passed.TryGetValue(Norm(t), out p);
            string folder; kept.TryGetValue(Norm(t), out folder);
            return new { id = t, title = t, img = p == null ? null : ImgUrl(p.Img), tried = p != null && p.ImageTried, folder };
        }).ToList();
        var byName = new Dictionary<string, string>();
        foreach (var it in pending) { byName[Norm(it.id)] = it.id; byName[Norm(it.title)] = it.id; }
        var wanted = Enumerable.Reverse(ReadWanted()).Select(t => {
            PassedEntry p; db.Passed.TryGetValue(Norm(t), out p);
            string installed; byName.TryGetValue(Norm(t), out installed);
            return new { id = t, title = t, img = p == null ? null : ImgUrl(p.Img), tried = p != null && p.ImageTried, wanted = true, installed };
        }).ToList();
        return new { pending, passed, wanted, showWanted = cfg.ShowWanted, customOrder = db.Order != null, playing = Playing() };
    }

    // Instalados en el orden de la pantalla: el puesto a mano (db.Order) y, detrás, los que no estén en él, por nombre
    static List<KeyValuePair<string, GameEntry>> SortedInstalled(HashSet<string> passedSet)
    {
        var pos = new Dictionary<string, int>();
        if (db.Order != null) for (int i = 0; i < db.Order.Count; i++) if (db.Order[i] != null && !pos.ContainsKey(db.Order[i])) pos[db.Order[i]] = i;
        return db.Games
            .Where(kv => !IsPassed(kv.Key, kv.Value, passedSet))
            .OrderBy(kv => { int i; return pos.TryGetValue(kv.Key, out i) ? i : int.MaxValue; })
            .ThenBy(kv => kv.Value.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ---------- Reordenar (mantener pulsada una caja y arrastrarla) ----------
    // Mueve "id" delante de "before" (vacío = al final), en el orden en que se ve la lista.
    static bool MoveIn(List<string> items, string id, string before, Func<string, string, bool> same)
    {
        int from = items.FindIndex(x => same(x, id));
        if (from < 0) return false;
        string item = items[from];
        items.RemoveAt(from);
        int to = string.IsNullOrEmpty(before) ? -1 : items.FindIndex(x => same(x, before));
        if (to < 0) items.Add(item); else items.Insert(to, item);
        return true;
    }

    static object Reorder(string list, string id, string before, string from)
    {
        if (string.IsNullOrEmpty(id)) return new { ok = false, error = "Falta el juego" };
        // Arrastrado de Pendientes a Pasados o al revés: primero cambia de lista (va arriba) y luego se coloca
        if (!string.IsNullOrEmpty(from) && from != list)
        {
            bool toPassed = from == "w" && list == "p";
            if (!toPassed && !(from == "p" && list == "w")) return new { ok = false, error = "Solo se puede arrastrar entre Pendientes y Pasados", state = State() };
            if (!(toPassed ? ReadWanted() : ReadPasados()).Any(t => SameTitle(t, id)))
                return new { ok = false, error = "\"" + id + "\" ya no está en " + (toPassed ? "pendientes" : "pasados"), state = State() };
            try {
                if (toPassed) { if (!ReadPasados().Any(t => SameTitle(t, id))) AppendPasado(id); EditLines(WantedPath, id, null); }
                else { if (!ReadWanted().Any(t => SameTitle(t, id))) AppendLineTo(WantedPath, id); EditLines(PasadosPath, id, null); }
            } catch (Exception ex) { return new { ok = false, error = "No pude guardar: " + ex.Message, state = State() }; }
            Log("INFO", (toPassed ? "Pendiente pasado (arrastrado): " : "Pasado devuelto a pendientes (arrastrado): ") + id);
        }
        if (list == "i")
        {
            var ids = SortedInstalled(new HashSet<string>(ReadPasados().Select(Norm))).Select(kv => kv.Key).ToList();
            if (!MoveIn(ids, id, before, string.Equals)) return new { ok = false, error = "Ese juego ya no está en instalados", state = State() };
            db.Order = ids;
            SaveDb();
            return new { ok = true, state = State() };
        }
        if (list != "w" && list != "p") return new { ok = false, error = "Lista desconocida" };
        // Pendientes y Pasados se ven al revés que el archivo (lo último apuntado, arriba): se mueve en ese orden
        // y se vuelve a escribir el archivo al derecho.
        string path = list == "w" ? WantedPath : PasadosPath;
        var shown = Enumerable.Reverse(list == "w" ? ReadWanted() : ReadPasados()).ToList();
        if (!MoveIn(shown, id, before, SameTitle)) return new { ok = false, error = "\"" + id + "\" ya no está en la lista", state = State() };
        shown.Reverse();
        try { File.WriteAllLines(path, shown, new UTF8Encoding(false)); }
        catch (Exception ex) { Error("Reordenar: no pude escribir " + path + ": " + ex.Message); return new { ok = false, error = "No pude guardar: " + ex.Message, state = State() }; }
        return new { ok = true, state = State() };
    }

    static object ResetOrder()
    {
        db.Order = null;
        SaveDb();
        Log("INFO", "Instalados: vuelta al orden alfabético");
        return new { ok = true, state = State() };
    }

    static string ImgUrl(string file)
    {
        return string.IsNullOrEmpty(file) || !File.Exists(Path.Combine(ImgDir, file)) ? null : "/img/" + Uri.EscapeDataString(file);
    }

    // ---------- Acciones ----------
    static object Launch(string id)
    {
        GameEntry g;
        if (!db.Games.TryGetValue(id, out g)) return new { ok = false, error = "Juego desconocido" };
        // Juegos de la biblioteca de Steam: los abre Steam (actualizaciones, nube, DRM...)
        if (g.Steam && !string.IsNullOrEmpty(g.AppId) && Regex.IsMatch(g.AppId, @"^\d+$")) {
            try { Process.Start("steam://rungameid/" + g.AppId); }
            catch (Exception ex) { Error("[" + id + "] Jugar con Steam: " + ex.Message); return new { ok = false, error = "No pude abrir Steam: " + ex.Message }; }
            Log("INFO", "[" + id + "] Jugar con Steam: " + g.AppId);
            g.LastPlayed = DateTime.Now.ToString("o");
            SaveDb();
            return new { ok = true };
        }
        if (g.Exe == null) { Error("[" + id + "] Jugar: no encuentro el ejecutable"); return new { ok = false, error = "No encuentro el ejecutable" }; }
        string exe = Path.Combine(GameDir(id), g.Exe);
        if (!File.Exists(exe)) { Error("[" + id + "] Jugar: no existe " + exe); return new { ok = false, error = "No existe " + g.Exe }; }
        try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true }); }
        catch (Exception ex) { Error("[" + id + "] Jugar: no pude arrancar " + exe + ": " + ex.Message); return new { ok = false, error = "No pude arrancarlo: " + ex.Message }; }
        Log("INFO", "[" + id + "] Jugar: " + g.Exe);
        g.LastPlayed = DateTime.Now.ToString("o");
        SaveDb();
        return new { ok = true };
    }

    // ---------- Jugando ----------
    static readonly Dictionary<string, string[]> exeNamesCache = new Dictionary<string, string[]>();

    static bool IsRunning(string id)
    {
        string[] names;
        if (!exeNamesCache.TryGetValue(id, out names)) {
            try {
                names = Directory.GetFiles(GameDir(id), "*.exe", SearchOption.AllDirectories)
                    .Select(f => Path.GetFileNameWithoutExtension(f))
                    .Where(n => !ExeBlacklist.Any(b => n.ToLowerInvariant().Contains(b)))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            } catch { names = new string[0]; }
            exeNamesCache[id] = names;
        }
        return names.Any(n => { var ps = Process.GetProcessesByName(n); bool r = ps.Length > 0; foreach (var p in ps) p.Dispose(); return r; });
    }

    static object Playing()
    {
        var set = new HashSet<string>(ReadPasados().Select(Norm));
        var last = db.Games
            .Where(kv => !string.IsNullOrEmpty(kv.Value.LastPlayed) && !IsPassed(kv.Key, kv.Value, set))
            .OrderByDescending(kv => kv.Value.LastPlayed).FirstOrDefault();
        if (last.Key == null) return null;
        return new {
            id = last.Key, title = last.Value.Title, img = ImgUrl(last.Value.Img),
            lastPlayed = last.Value.LastPlayed, running = IsRunning(last.Key)
        };
    }

    // ---------- Ficha (Steam) ----------
    static string AppIdFor(string id, bool passed)
    {
        if (passed) { PassedEntry p; return db.Passed.TryGetValue(Norm(id), out p) ? p.AppId : null; }
        GameEntry g; return db.Games.TryGetValue(id, out g) ? g.AppId : null;
    }

    static object Info(string appId)
    {
        if (string.IsNullOrEmpty(appId)) { Warn("Ficha: juego sin tienda (Steam, GOG o Epic), no hay información"); return new { error = "Sin datos de la tienda" }; }
        if (IsGog(appId)) {
            try { return GogInfo(appId.Substring(4)); }
            catch (Exception ex) { Error("Ficha: GOG no devolvió datos para " + appId + ": " + ex.Message); return new { error = "GOG no devolvió datos" }; }
        }
        if (IsEpic(appId)) {
            try { return EpicInfo(appId.Substring(5)); }
            catch (Exception ex) { Error("Ficha: Epic (egdata) no devolvió datos para " + appId + ": " + ex.Message); return new { error = "Epic no devolvió datos" }; }
        }
        if (!Regex.IsMatch(appId, @"^\d{1,10}$")) return new { error = "Sin datos de la tienda" };
        Directory.CreateDirectory(Path.Combine(DataDir, "info"));
        string cache = Path.Combine(DataDir, "info", appId + ".json");
        if (File.Exists(cache) && (DateTime.Now - File.GetLastWriteTime(cache)).TotalDays < 14) {
            var cached = Json.DeserializeObject(File.ReadAllText(cache, Encoding.UTF8)) as Dictionary<string, object>;
            if (cached != null && cached.ContainsKey("trailers")) return cached;   // las de antes de la 1.20 no traen tráileres: se piden otra vez
        }

        var details = GetJson("https://store.steampowered.com/api/appdetails?appids=" + appId + "&l=" + cfg.SteamLanguage + "&cc=" + cfg.SteamCountry);
        var entry = details[appId] as Dictionary<string, object>;
        if (entry == null || !true.Equals(entry["success"])) { Error("Ficha: Steam no devolvió datos para el AppID " + appId + " (¿retirado o restringido por región?)"); return new { error = "Steam no devolvió datos" }; }
        var d = (Dictionary<string, object>)entry["data"];
        Func<string, object> get = k => d.ContainsKey(k) ? d[k] : null;

        var genres = (get("genres") as object[] ?? new object[0]).Cast<Dictionary<string, object>>().Select(x => x["description"] as string).ToArray();
        // Hasta 2 tráileres (primero los destacados) en las primeras casillas y luego capturas, 8 en total
        var movies = (get("movies") as object[] ?? new object[0]).OfType<Dictionary<string, object>>()
            .OrderByDescending(m => m.ContainsKey("highlight") && true.Equals(m["highlight"]))
            .Select(m => new { m, url = MovieUrl(m), thumb = m.ContainsKey("thumbnail") ? m["thumbnail"] as string : null })
            .Where(x => x.url != null && x.thumb != null).Take(2)
            .Select(x => new Dictionary<string, object> { { "thumb", x.thumb }, { "full", x.thumb }, { "video", x.url } }).ToArray();
        var shots = movies.Concat((get("screenshots") as object[] ?? new object[0]).Cast<Dictionary<string, object>>().Take(8 - movies.Length)
            .Select(x => new Dictionary<string, object> { { "thumb", x["path_thumbnail"] }, { "full", x["path_full"] } })).ToArray();
        var rel = get("release_date") as Dictionary<string, object>;
        var price = get("price_overview") as Dictionary<string, object>;
        var devs = get("developers") as object[];

        int recommendations = 0;
        var rec = get("recommendations") as Dictionary<string, object>;
        if (rec != null && rec.ContainsKey("total")) recommendations = Convert.ToInt32(rec["total"]);

        var info = new Dictionary<string, object> {
            { "appId", appId }, { "store", "steam" }, { "name", get("name") }, { "description", get("short_description") },
            { "header", get("header_image") }, { "release", rel != null ? rel["date"] : null },
            { "developers", devs != null ? string.Join(", ", devs.Cast<string>()) : null },
            { "price", true.Equals(get("is_free")) ? "Gratis" : price != null ? price["final_formatted"] : null },
            { "genres", genres }, { "screenshots", shots }, { "trailers", movies.Length },
            { "recommendations", recommendations }
        };
        File.WriteAllText(cache, Json.Serialize(info), new UTF8Encoding(false));
        return info;
    }

    // Vídeo de un tráiler de Steam: mp4 o webm (mejor calidad primero); los más nuevos solo traen HLS
    static string MovieUrl(Dictionary<string, object> m)
    {
        foreach (var kind in new[] { "mp4", "webm" }) {
            var v = m.ContainsKey(kind) ? m[kind] as Dictionary<string, object> : null;
            if (v == null) continue;
            foreach (var q in new[] { "max", "480" })
                if (v.ContainsKey(q) && v[q] is string) return Regex.Replace((string)v[q], "^http:", "https:");
        }
        return m.ContainsKey("hls_h264") ? m["hls_h264"] as string : null;
    }

    static object OpenFolder(string id)
    {
        string dir = GameDir(id);
        if (!db.Games.ContainsKey(id) || !Directory.Exists(dir)) return new { ok = false, error = "La carpeta ya no existe" };
        Process.Start("explorer.exe", "\"" + dir + "\"");
        return new { ok = true };
    }

    static object OpenSteam(string appId)
    {
        if (IsGog(appId)) {   // página del juego en GOG (enlace de su ficha, que ya está guardada al abrirla)
            string link = null;
            try { link = Str(GogInfo(appId.Substring(4)) as Dictionary<string, object>, "link"); } catch { }
            if (link == null || !Regex.IsMatch(link, @"^https://www\.gog\.com/")) return new { ok = false, error = "Sin página de GOG" };
            Process.Start(link);
            return new { ok = true };
        }
        if (IsEpic(appId)) {
            string link = null;
            try { link = Str(EpicInfo(appId.Substring(5)) as Dictionary<string, object>, "link"); } catch { }
            if (link == null || !Regex.IsMatch(link, @"^https://store\.epicgames\.com/[a-zA-Z-]+/p/[a-z0-9-]+$")) return new { ok = false, error = "Sin página de Epic" };
            Process.Start(link);
            return new { ok = true };
        }
        if (string.IsNullOrEmpty(appId) || !Regex.IsMatch(appId, @"^\d+$")) return new { ok = false, error = "Sin página de Steam" };
        Process.Start("https://store.steampowered.com/app/" + appId);
        return new { ok = true };
    }

    static object MarkDone(string id)
    {
        GameEntry g;
        if (!db.Games.TryGetValue(id, out g)) return new { ok = false, error = "Juego desconocido" };
        if (IsRunning(id)) return new { ok = false, error = "Cierra el juego antes de marcarlo como pasado" };

        // Primero la carpeta (según AlMarcarPasado): si falla (archivo en uso...), no se marca nada.
        // Las otras carpetas son de solo lectura: sus juegos solo se ocultan, nunca se borran.
        string dir = GameDir(id);
        bool readOnly = g.Root != null;
        if (IsProgramFolder(dir)) { Error("[" + id + "] Pasado: rechazado, es la carpeta del propio programa"); return new { ok = false, error = "Esa carpeta es la de Aurora: no se puede borrar" }; }
        // Primero se apunta (si Pasados.txt no se puede escribir, no se borra nada)
        try { AppendPasado(g.Title); try { EditLines(WantedPath, g.Title, null); EditLines(WantedPath, id, null); } catch { } }
        catch (Exception ex) { Error("[" + id + "] Pasado: no pude escribir " + PasadosPath + ": " + ex.Message); return new { ok = false, error = "No pude guardar en la lista de pasados: " + ex.Message }; }
        if (!readOnly && cfg.OnPassed != "mantener" && Directory.Exists(dir)) {
            try {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    cfg.OnPassed == "borrar" ? Microsoft.VisualBasic.FileIO.RecycleOption.DeletePermanently
                                             : Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            } catch (Exception ex) {
                Error("[" + id + "] Pasado: no pude eliminar la carpeta (" + cfg.OnPassed + "): " + ex.Message);
                try { RemovePassed(g.Title); } catch { }   // se deshace el apunte: sigue pendiente
                return new { ok = false, error = "No pude eliminar la carpeta: " + ex.Message };
            }
        }
        Log("INFO", "[" + id + "] Marcado como pasado (" + (readOnly ? "otra carpeta: solo se oculta" : cfg.OnPassed) + ")");

        db.Passed[Norm(g.Title)] = new PassedEntry { AppId = g.AppId, Img = g.Img, ImageTried = !string.IsNullOrEmpty(g.Img) };
        // Si la carpeta sigue (mantener u otra carpeta), el juego se conserva con su portada, tienda y nombre:
        // así puede volver a pendientes tal cual. Solo se olvida si su carpeta ya no existe.
        if (!Directory.Exists(dir)) { db.Games.Remove(id); exeNamesCache.Remove(id); }
        SaveDb();
        return State();
    }

    // ---------- Imágenes de Steam ----------
    static object FetchImage(string id, bool passed, bool force)
    {
        string appId = null, searchTerm = id;
        GameEntry g = null; PassedEntry p = null;
        if (passed) {
            string key = Norm(id);
            if (!db.Passed.TryGetValue(key, out p)) { p = new PassedEntry(); db.Passed[key] = p; }
            if (!force && (p.Img != null || p.ImageTried)) return new { img = ImgUrl(p.Img) };
            appId = p.AppId;
        } else {
            if (!db.Games.TryGetValue(id, out g)) return new { img = (string)null };
            if (!force && (g.Img != null || g.ImageTried)) return new { img = ImgUrl(g.Img), title = g.Title };
            appId = g.AppId;
        }

        string img = null, steamName = null;
        string who = "[" + (passed ? "pasado: " : "") + id + "] Imagen: ";
        // Orden: con el nombre de la carpeta, Steam → GOG → Epic → SteamGridDB (solo la portada).
        // Solo si nada de eso da resultado, se prueba con los nombres que se leen dentro (ejecutable,
        // package.json…), exigiendo más parecido: dentro puede haber un emulador u otro programa.
        bool noStore = appId == NoStore, searched = false, fromSgdb = false;
        if (noStore) Log("INFO", who + "marcado como \"no está en ninguna tienda\": solo SteamGridDB");
        else if (string.IsNullOrEmpty(appId)) {
            double score;
            appId = FindInStores(searchTerm, who, 0.5, out score);
            searched = true;
            // La tienda solo ha dado "lo más parecido": si SteamGridDB tiene el nombre exacto de la carpeta, mejor ese
            // (lo mismo que elegir "No está en ninguna tienda" en Corregir). Evita portadas y fichas de otro juego.
            if (appId != null && score < 0.99) {
                img = SgdbImage(searchTerm, who, 0.99);
                if (img != null) {
                    Log("INFO", who + "la tienda no tiene el nombre exacto y SteamGridDB sí: lo marco como \"no está en ninguna tienda\"");
                    appId = NoStore; fromSgdb = true;
                }
            }
        }
        else Log("INFO", who + "uso el " + StoreLabel(appId) + " " + appId + " (guardado)");
        if (img == null) img = StoreImage(appId, who, out steamName);
        if (img == null) { img = SgdbImage(searchTerm, who); fromSgdb = img != null; }
        if (img == null && searched && appId == null && g != null) {
            var alts = AltNames(id, g);
            foreach (var alt in alts) {
                Log("INFO", who + "pruebo con \"" + alt + "\", sacado de los archivos del juego");
                string found = FindInStores(alt, who, 0.8);
                if (found == null) continue;
                appId = found;
                img = StoreImage(appId, who, out steamName);
                if (img != null) break;
            }
            if (img == null && alts.Count > 0) { img = SgdbImage(alts[0], who); fromSgdb = img != null; }
        }
        if (img == null) Error(who + "sin portada. Corrígelo desde la ficha (Corregir) o ponle una imagen propia");
        if (fromSgdb) steamName = null;   // SteamGridDB solo da la imagen: el nombre se queda como estaba

        if (passed) { p.AppId = appId; p.ImageTried = true; if (img != null) p.Img = img; }
        else {
            g.AppId = appId; g.ImageTried = true;
            if (img != null) { g.Img = img; if (!string.IsNullOrEmpty(steamName) && !g.CustomTitle) g.Title = steamName; }
        }
        SaveDb();
        return new { img = ImgUrl(img), title = g != null ? g.Title : id };
    }

    // "Corregir → No está en ninguna tienda": no se busca en tiendas, solo la portada en SteamGridDB.
    const string NoStore = "none";

    // Descarga la portada del juego ya identificado en Steam, GOG o Epic (null si no hay o falla).
    static string StoreImage(string appId, string who, out string steamName)
    {
        string img = null; steamName = null;
        if (string.IsNullOrEmpty(appId) || appId == NoStore) return null;
        try {
            if (IsGog(appId)) {
                try { img = GogImage(appId.Substring(4), who, out steamName); }
                catch (Exception ex) { Error(who + "fallo de red o de GOG: " + ex.GetType().Name + ": " + ex.Message); }
            }
            else if (IsEpic(appId)) {
                try { img = EpicImage(appId.Substring(5), who, out steamName); }
                catch (Exception ex) { Error(who + "fallo de red o de Epic (egdata): " + ex.GetType().Name + ": " + ex.Message); }
            }
            else if (Regex.IsMatch(appId, @"^\d{1,10}$")) {
                var details = GetJson("https://store.steampowered.com/api/appdetails?appids=" + appId + "&filters=basic&l=english");
                var entry = details.ContainsKey(appId) ? details[appId] as Dictionary<string, object> : null;
                if (entry != null && true.Equals(entry["success"])) {
                    var data = (Dictionary<string, object>)entry["data"];
                    steamName = data["name"] as string;
                    string url = data["header_image"] as string;
                    if (url != null) {
                        string file = appId + ".jpg";
                        using (var wc = NewClient()) wc.DownloadFile(url, Path.Combine(ImgDir, file));
                        img = file;
                        Log("INFO", who + "descargada de AppID " + appId + " (\"" + steamName + "\")");
                    } else Error(who + "Steam no tiene imagen de cabecera para el AppID " + appId + " (\"" + steamName + "\")");
                } else Error(who + "Steam no devolvió datos para el AppID " + appId + " (¿retirado o restringido por región?)");
            }
        } catch (Exception ex) { Error(who + "fallo de red o de Steam: " + ex.GetType().Name + ": " + ex.Message); }
        return img;
    }

    // ---------- Nombre de carpeta → nombre del juego ----------
    // Las carpetas descargadas traen puntos, versiones, grupos de repack y etiquetas:
    // "Atomic.Heart.Ultimate.Edition.InsanRamZes" → "Atomic Heart Ultimate Edition".
    static readonly HashSet<string> JunkTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "insanramzes", "fitgirl", "dodi", "elamigos", "codex", "plaza", "skidrow", "reloaded", "cpy", "empress", "tenoke", "rune",
        "flt", "fairlight", "razor1911", "darksiders", "goldberg", "onlinefix", "steamrip", "kaos", "xatab", "chovka", "decepticon",
        "igggames", "igg", "gog", "repack", "repacked", "portable", "cracked", "crack", "proper", "multi", "multilanguage",
        "multilang", "x64", "x86", "64bit", "32bit", "setup", "installer", "anadius", "p2p", "tinyrepacks", "masquerade",
        "catalyst", "mechanics", "torrent", "dlcs", "dlc", "preinstalled", "prepatched", "steamworks", "fix"
    };
    static readonly Regex EditionRx = new Regex(
        @"\b(game of the year|goty|ultimate|deluxe|digital deluxe|definitive|complete|gold|premium|enhanced|special|collectors?|anniversary|legendary|standard|directors? cut|bundle)\b(\s+edition)?|\bedition\b",
        RegexOptions.IgnoreCase);

    static string PrettyName(string folder)
    {
        string s = folder ?? "";
        s = Regex.Replace(s, @"[\[\(\{][^\]\)\}]*[\]\)\}]", " ");                                   // [FitGirl Repack], (2023)…
        s = Regex.Replace(s, @"[\s._-]v\s?\d+([._]\d+)*[a-z]?\b", " ", RegexOptions.IgnoreCase);     // v1.0.2
        s = Regex.Replace(s, @"\b(build|update|upd|b)[\s._]?\d{3,}\b", " ", RegexOptions.IgnoreCase); // Build 12345
        s = Regex.Replace(s, @"\bmulti[\s._]?\d+\b", " ", RegexOptions.IgnoreCase);                  // MULTi10
        s = Regex.Replace(s, @"\b(incl|including)\b.*$", " ", RegexOptions.IgnoreCase);              // Incl. All DLCs…
        s = Regex.Replace(s, @"-([A-Za-z0-9]+)$", m =>                                                // …-RUNE, -InsanRamZes
            JunkTags.Contains(m.Groups[1].Value) || Regex.IsMatch(m.Groups[1].Value, "^[A-Z0-9]{3,}$") ? " " : m.Value);
        s = Regex.Replace(s, @"(?<=[A-Za-z0-9])[._](?=[A-Za-z0-9])|_", " ");                         // Atomic.Heart → Atomic Heart
        var words = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                     .Where(w => !JunkTags.Contains(Regex.Replace(w, "[^A-Za-z0-9]", ""))).ToList();
        s = string.Join(" ", words).Trim(' ', '-', '.', ',', '+');
        return s.Length > 0 ? s : folder;
    }

    // Parecido entre un nombre de Steam y el buscado (0 a 1): igual sin signos = 1; si no, palabras en común.
    static double Likeness(string steamName, string want)
    {
        if (Norm(steamName) == Norm(want)) return 1;
        Func<string, HashSet<string>> words = x => new HashSet<string>(Regex.Split((x ?? "").ToLowerInvariant(), "[^a-z0-9]+")
            .Where(w => w != "" && w != "the" && w != "of" && w != "and" && w != "edition"));
        Func<string, string> roman = w => { int i = Array.IndexOf(Romans, w); return i >= 0 ? (i + 2).ToString() : w; };   // II → 2
        var a = new HashSet<string>(words(steamName).Select(roman)); var b = new HashSet<string>(words(want).Select(roman));
        if (a.Count == 0 || b.Count == 0) return 0;
        double score = 2.0 * a.Intersect(b).Count() / (a.Count + b.Count);
        // Número de entrega distinto = otro juego de la saga ("Kingdom Hearts IV" no es "Kingdom Hearts 358/2"):
        // un número que tiene la tienda y no el buscado, o al revés (salvo los años).
        bool extraInStore = a.Any(w => Regex.IsMatch(w, @"^\d+$") && !b.Contains(w) && !Regex.IsMatch(w, @"^(19[89]\d|20\d\d)$"));
        bool extraInWant = b.Any(w => Regex.IsMatch(w, @"^\d+$") && !a.Contains(w) && !Regex.IsMatch(w, @"^(19[89]\d|20\d\d)$"));
        if (extraInStore || extraInWant) score = Math.Min(score, 0.45);
        return score;
    }
    static readonly string[] Romans = { "ii", "iii", "iv", "v", "vi", "vii", "viii", "ix", "x" };

    // Busca en Steam probando de la versión más completa del nombre a la más corta, y se queda con el
    // resultado que más se parezca. Si nada se parece lo bastante, no elige ninguno (mejor sin portada que
    // con la de otro juego): se corrige a mano desde la ficha.
    // Nombres a probar, del más completo al más corto (para Steam, GOG, Epic y SteamGridDB).
    static List<string> SearchTerms(string term, out string clean, out string noEdition)
    {
        clean = PrettyName(term);
        noEdition = Regex.Replace(EditionRx.Replace(clean, " "), @"\s+", " ").Trim(' ', '-', ':');
        if (noEdition.Length < 2) noEdition = clean;
        var terms = new List<string> { clean, noEdition };
        int dash = clean.IndexOf(" - "); if (dash > 0) terms.Add(clean.Substring(0, dash));
        var words = noEdition.Split(' ');
        for (int n = Math.Min(words.Length - 1, 4); n >= 2; n--) terms.Add(string.Join(" ", words.Take(n)));
        if (words.Length > 1 && words[0].Length >= 5) terms.Add(words[0]);   // último recurso: la primera palabra
        return terms.Where(t => t.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).Take(7).ToList();
    }

    static string SearchSteam(string term, string who, double min = 0.5)
    {
        string clean, noEdition;
        var terms = SearchTerms(term, out clean, out noEdition);

        Dictionary<string, object> best = null; double bestScore = 0; string bestTerm = null; int searched = 0;
        foreach (var t in terms) {
            var res = GetJson("https://store.steampowered.com/api/storesearch/?cc=" + cfg.SteamCountry + "&l=english&term=" + Uri.EscapeDataString(t));
            searched++;
            var items = res.ContainsKey("items") ? res["items"] as object[] : null;
            if (items == null) continue;
            foreach (var i in items.Cast<Dictionary<string, object>>()) {
                string name = i["name"] as string ?? "";
                if (Regex.IsMatch(name, @"\b(Demo|Soundtrack|OST|Supporter|Artbook|Season Pass)\b", RegexOptions.IgnoreCase)) continue;
                double s = Math.Max(Likeness(name, noEdition), Likeness(name, clean));
                if (s > bestScore) { bestScore = s; best = i; bestTerm = t; }
            }
            if (bestScore >= 0.99) break;   // coincidencia exacta: no hace falta seguir
        }
        if (best != null && bestScore >= min) {
            if (bestScore < 0.99) Warn(who + "sin coincidencia exacta en Steam; elijo \"" + best["name"] + "\" (" + best["id"] + ", parecido " + bestScore.ToString("0.00") + ", buscando \"" + bestTerm + "\"). Si no es, corrígelo desde la ficha (✎ Corregir)");
            else if (Norm(clean) != Norm(term)) Log("INFO", who + "encontrado como \"" + best["name"] + "\" buscando \"" + bestTerm + "\"");
            lastMatchScore = bestScore;
            return Convert.ToString(best["id"]);
        }
        if (best != null) Warn(who + "lo más parecido en Steam es \"" + best["name"] + "\" (" + best["id"] + ") y no se parece lo bastante: no lo uso. Búsquedas: \"" + string.Join("\", \"", terms.Take(searched)) + "\". Corrígelo desde la ficha (✎ Corregir)");
        else Warn(who + "no encontrado en Steam. Búsquedas probadas: \"" + string.Join("\", \"", terms.Take(searched)) + "\" → 0 resultados");
        return null;
    }

    // ---------- GOG (si Steam no lo encuentra) ----------
    // El juego de GOG se guarda en el campo AppId como "gog:<id>"; los de Steam son solo números.
    static bool IsGog(string appId) { return appId != null && Regex.IsMatch(appId, @"^gog:\d{1,12}$"); }
    static string Str(Dictionary<string, object> d, string k)
    {
        object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;
    }
    static Dictionary<string, object> Dict(Dictionary<string, object> d, string k)
    {
        object v; return d != null && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null;
    }
    static string GogLocale { get { return cfg.SteamLanguage == "spanish" || cfg.SteamLanguage == "latam" ? "es-ES" : "en-US"; } }

    // Resultados del catálogo de GOG ya vistos (id → producto), para no repetir la búsqueda al bajar portada y ficha
    static readonly Dictionary<string, Dictionary<string, object>> gogSeen = new Dictionary<string, Dictionary<string, object>>();

    static List<Dictionary<string, object>> GogSearch(string term, int limit)
    {
        var res = GetJson("https://catalog.gog.com/v1/catalog?limit=" + limit + "&query=like:" + Uri.EscapeDataString(term) +
            "&order=desc:score&productType=in:game,pack&countryCode=ES&locale=" + GogLocale + "&currencyCode=EUR");
        var list = ((res.ContainsKey("products") ? res["products"] as object[] : null) ?? new object[0])
            .Cast<Dictionary<string, object>>().Where(p => Str(p, "id") != null).ToList();
        lock (gogSeen) foreach (var p in list) gogSeen[Str(p, "id")] = p;
        return list;
    }

    static Dictionary<string, object> GogCatalogEntry(string gid, string title)
    {
        Dictionary<string, object> p;
        lock (gogSeen) if (gogSeen.TryGetValue(gid, out p)) return p;
        if (string.IsNullOrEmpty(title)) return null;
        try { return GogSearch(title, 10).FirstOrDefault(x => Str(x, "id") == gid); } catch { return null; }
    }

    static string SearchGog(string term, string who, double min = 0.5)
    {
        string clean, noEdition;
        var terms = SearchTerms(term, out clean, out noEdition).Take(4).ToList();
        Dictionary<string, object> best = null; double bestScore = 0;
        try {
            foreach (var t in terms) {
                foreach (var p in GogSearch(t, 5)) {
                    string name = Str(p, "title") ?? "";
                    if (Regex.IsMatch(name, @"\b(Soundtrack|OST|Artbook|Season Pass|Upgrade)\b", RegexOptions.IgnoreCase)) continue;
                    double s = Math.Max(Likeness(name, noEdition), Likeness(name, clean));
                    if (s > bestScore) { bestScore = s; best = p; }
                }
                if (bestScore >= 0.99) break;
            }
        } catch (Exception ex) { Warn(who + "fallo al buscar en GOG: " + ex.GetType().Name + ": " + ex.Message); return null; }
        if (best != null && bestScore >= min) {
            Log("INFO", who + "encontrado en GOG como \"" + Str(best, "title") + "\" (" + Str(best, "id") + ", parecido " + bestScore.ToString("0.00") + ")");
            lastMatchScore = bestScore;
            return "gog:" + Str(best, "id");
        }
        Warn(who + "tampoco está en GOG" + (best != null ? " (lo más parecido: \"" + Str(best, "title") + "\", no se parece lo bastante)" : ""));
        return null;
    }

    static string FullUrl(string u) { return u == null ? null : u.StartsWith("//") ? "https:" + u : u; }

    // Descarga la portada de GOG: la horizontal del catálogo y, si no, el logo de la ficha.
    static string GogImage(string gid, string who, out string name)
    {
        var prod = GetJson("https://api.gog.com/products/" + gid + "?locale=" + GogLocale);
        name = Str(prod, "title");
        var cat = GogCatalogEntry(gid, name);
        string url = Str(cat, "coverHorizontal");
        if (url == null) { var im = Dict(prod, "images"); url = FullUrl(Str(im, "logo2x") ?? Str(im, "logo")); }
        if (url == null) { Error(who + "GOG no tiene portada para \"" + name + "\" (" + gid + ")"); return null; }
        string ext = Regex.Match(url, @"\.(png|jpg|jpeg|webp)(\?|$)", RegexOptions.IgnoreCase).Success ? Path.GetExtension(url.Split('?')[0]).ToLowerInvariant() : ".jpg";
        string file = "gog_" + gid + ext;
        using (var wc = NewClient()) wc.DownloadFile(url, Path.Combine(ImgDir, file));
        Log("INFO", who + "descargada de GOG " + gid + " (\"" + name + "\")");
        return file;
    }

    static string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        string s = Regex.Replace(html, @"<(br|/p|/li|/h\d)\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, "<[^>]+>", "");
        s = WebUtility.HtmlDecode(s);
        s = Regex.Replace(s, @"[ \t]+", " ");
        s = Regex.Replace(s, @"\s*\n\s*", "\n").Trim();
        int cut = s.IndexOf('\n', Math.Min(s.Length, 280));                // primer párrafo largo, como el resumen de Steam
        if (s.Length > 700) s = s.Substring(0, cut > 0 && cut < 700 ? cut : 700).TrimEnd() + (cut > 0 && cut < 700 ? "" : "…");
        return s.Replace("\n", " ");
    }

    static object GogInfo(string gid)
    {
        Directory.CreateDirectory(Path.Combine(DataDir, "info"));
        string cache = Path.Combine(DataDir, "info", "gog_" + gid + ".json");
        if (File.Exists(cache) && (DateTime.Now - File.GetLastWriteTime(cache)).TotalDays < 14)
            return Json.DeserializeObject(File.ReadAllText(cache, Encoding.UTF8));
        var prod = GetJson("https://api.gog.com/products/" + gid + "?expand=description,screenshots&locale=" + GogLocale);
        string title = Str(prod, "title");
        var cat = GogCatalogEntry(gid, title);
        var desc = Dict(prod, "description");
        string text = StripHtml(Str(desc, "lead")) ?? StripHtml(Str(desc, "full"));
        if (string.IsNullOrEmpty(text) && desc != null && Str(desc, "full") != null) text = StripHtml(Str(desc, "full"));
        string release = null; DateTime rd;
        string rds = Str(prod, "release_date") ?? "";
        if (rds.Length >= 10 && DateTime.TryParseExact(rds.Substring(0, 10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out rd)) release = rd.ToString("d MMM yyyy", new System.Globalization.CultureInfo(GogLocale));
        var genres = cat != null && cat.ContainsKey("genres") ? (cat["genres"] as object[] ?? new object[0]).OfType<Dictionary<string, object>>().Select(x => Str(x, "name")).Where(x => x != null).ToArray() : new string[0];
        var devs = cat != null && cat.ContainsKey("developers") ? (cat["developers"] as object[] ?? new object[0]).Select(x => Convert.ToString(x)).ToArray() : new string[0];
        var shots = ((prod.ContainsKey("screenshots") ? prod["screenshots"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>()
            .Select(x => Str(x, "formatter_template_url")).Where(u => u != null && u.Contains("{formatter}")).Take(8)
            .Select(u => new Dictionary<string, object> { { "thumb", u.Replace("{formatter}", "ggvgm") }, { "full", u.Replace("{formatter}", "ggvgl_2x") } }).ToArray();
        string link = Str(Dict(prod, "links"), "product_card");
        var info = new Dictionary<string, object> {
            { "appId", "gog:" + gid }, { "store", "gog" }, { "link", link }, { "name", title }, { "description", text },
            { "release", release }, { "developers", devs.Length > 0 ? string.Join(", ", devs) : null }, { "price", null },
            { "genres", genres }, { "screenshots", shots }, { "recommendations", 0 }
        };
        File.WriteAllText(cache, Json.Serialize(info), new UTF8Encoding(false));
        return info;
    }

    // ---------- Epic Games Store (vía egdata.app, API no oficial; penúltima opción) ----------
    // El juego de Epic se guarda en AppId como "epic:<id de oferta>" (32 caracteres hexadecimales).
    static bool IsEpic(string appId) { return appId != null && Regex.IsMatch(appId, @"^epic:[0-9a-f]{32}$"); }
    static string StoreLabel(string appId) { return IsGog(appId) ? "juego de GOG" : IsEpic(appId) ? "juego de Epic" : "AppID"; }
    const string EgdataApi = "https://api.egdata.app";

    static List<Dictionary<string, object>> EpicSearch(string term, int limit)
    {
        var res = GetJson(EgdataApi + "/autocomplete?query=" + Uri.EscapeDataString(term));
        return ((res.ContainsKey("elements") ? res["elements"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>()
            .Where(o => Str(o, "offerType") == "BASE_GAME" && Regex.IsMatch(Str(o, "id") ?? "", "^[0-9a-fA-F]{32}$"))
            .Take(limit).ToList();
    }

    static string SearchEpic(string term, string who, double min = 0.5)
    {
        string clean, noEdition;
        var terms = SearchTerms(term, out clean, out noEdition).Take(3).ToList();
        Dictionary<string, object> best = null; double bestScore = 0;
        try {
            foreach (var t in terms) {
                foreach (var o in EpicSearch(t, 8)) {
                    double s = Math.Max(Likeness(Str(o, "title"), noEdition), Likeness(Str(o, "title"), clean));
                    if (s > bestScore) { bestScore = s; best = o; }
                }
                if (bestScore >= 0.99) break;
            }
        } catch (Exception ex) { Warn(who + "fallo al buscar en Epic (egdata): " + ex.GetType().Name + ": " + ex.Message); return null; }
        if (best != null && bestScore >= min) {
            Log("INFO", who + "encontrado en Epic como \"" + Str(best, "title") + "\" (parecido " + bestScore.ToString("0.00") + ")");
            lastMatchScore = bestScore;
            return "epic:" + Str(best, "id").ToLowerInvariant();
        }
        Warn(who + "tampoco está en Epic" + (best != null ? " (lo más parecido: \"" + Str(best, "title") + "\", no se parece lo bastante)" : ""));
        return null;
    }

    // Imagen de la oferta por orden de preferencia (las horizontales primero)
    static string EpicKeyImage(Dictionary<string, object> offer, params string[] types)
    {
        var imgs = ((offer != null && offer.ContainsKey("keyImages") ? offer["keyImages"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>().ToList();
        foreach (var t in types) {
            var hit = imgs.FirstOrDefault(i => Str(i, "type") == t && (Str(i, "url") ?? "").StartsWith("https://"));
            if (hit != null) return Str(hit, "url");
        }
        return null;
    }

    static string EpicImage(string eid, string who, out string name)
    {
        var offer = GetJson(EgdataApi + "/offers/" + eid);
        name = Str(offer, "title");
        string url = EpicKeyImage(offer, "OfferImageWide", "DieselStoreFrontWide", "featuredMedia", "Thumbnail", "DieselStoreFrontTall", "OfferImageTall");
        if (url == null) { Error(who + "Epic no tiene portada para \"" + name + "\""); return null; }
        string ext = Path.GetExtension(url.Split('?')[0]).ToLowerInvariant();
        if (!ImageExts.Contains(ext)) ext = ".jpg";
        string file = "epic_" + eid + ext;
        using (var wc = NewClient()) wc.DownloadFile(url, Path.Combine(ImgDir, file));
        Log("INFO", who + "descargada de Epic (\"" + name + "\")");
        return file;
    }

    static object EpicInfo(string eid)
    {
        Directory.CreateDirectory(Path.Combine(DataDir, "info"));
        string cache = Path.Combine(DataDir, "info", "epic_" + eid + ".json");
        if (File.Exists(cache) && (DateTime.Now - File.GetLastWriteTime(cache)).TotalDays < 14)
            return Json.DeserializeObject(File.ReadAllText(cache, Encoding.UTF8));
        var offer = GetJson(EgdataApi + "/offers/" + eid);
        string title = Str(offer, "title");
        string release = null; DateTime rd; string rds = Str(offer, "releaseDate") ?? Str(offer, "pcReleaseDate") ?? "";
        if (rds.Length >= 10 && DateTime.TryParseExact(rds.Substring(0, 10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out rd)) release = rd.ToString("d MMM yyyy", new System.Globalization.CultureInfo(GogLocale));
        var tags = ((offer.ContainsKey("tags") ? offer["tags"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>()
            .Where(t => Str(t, "groupName") == null || Str(t, "groupName") == "genre").Select(t => Str(t, "name")).Where(t => t != null).Take(5).ToArray();
        // Capturas: la galería de la oferta (/media) y, si no hay, las GalleryImage de keyImages
        var shotUrls = new List<string>();
        try {
            var media = GetJson(EgdataApi + "/offers/" + eid + "/media");
            shotUrls.AddRange(((media.ContainsKey("images") ? media["images"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>().Select(x => Str(x, "src")));
        } catch (Exception ex) { Warn("Ficha de Epic \"" + title + "\": sin galería (" + ex.Message + ")"); }
        if (shotUrls.Count == 0)
            shotUrls.AddRange(((offer.ContainsKey("keyImages") ? offer["keyImages"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>()
                .Where(i => Str(i, "type") == "GalleryImage").Select(i => Str(i, "url")));
        var shots = shotUrls.Where(u => u != null && u.StartsWith("https://")).Distinct().Take(8)
            .Select(u => new Dictionary<string, object> { { "thumb", u }, { "full", u } }).ToArray();
        // Enlace de la tienda: store.epicgames.com/<idioma>/p/<slug>
        string slug = Str(offer, "productSlug");
        if (string.IsNullOrEmpty(slug)) {
            var maps = ((offer.ContainsKey("offerMappings") ? offer["offerMappings"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>().ToList();
            var home = maps.FirstOrDefault(m => Str(m, "pageType") == "productHome") ?? maps.FirstOrDefault();
            slug = Str(home, "pageSlug");
        }
        if (slug != null) slug = Regex.Replace(slug, "/home$", "");
        string link = slug != null && Regex.IsMatch(slug, "^[a-z0-9-]+$") ? "https://store.epicgames.com/" + GogLocale + "/p/" + slug : null;
        var info = new Dictionary<string, object> {
            { "appId", "epic:" + eid }, { "store", "epic" }, { "link", link }, { "name", title }, { "description", Str(offer, "description") },
            { "release", release }, { "developers", Str(offer, "developerDisplayName") ?? Str(Dict(offer, "seller"), "name") }, { "price", null },
            { "genres", tags }, { "screenshots", shots }, { "recommendations", 0 }
        };
        File.WriteAllText(cache, Json.Serialize(info), new UTF8Encoding(false));
        return info;
    }

    // Steam → GOG → Epic con un nombre. Un fallo de red en una tienda no impide probar la siguiente.
    // Parecido del último juego elegido en una tienda (por hilo: se buscan varias portadas a la vez)
    [ThreadStatic] static double lastMatchScore;

    static string FindInStores(string term, string who, double min) { double score; return FindInStores(term, who, min, out score); }
    static string FindInStores(string term, string who, double min, out double score)
    {
        string appId = null; lastMatchScore = 0;
        try { appId = SearchSteam(term, who, min); } catch (Exception ex) { Warn(who + "fallo al buscar en Steam: " + ex.GetType().Name + ": " + ex.Message); }
        if (appId == null) try { appId = SearchGog(term, who, min); } catch (Exception ex) { Warn(who + "GOG: " + ex.Message); }
        if (appId == null) appId = SearchEpic(term, who, min);
        score = appId != null ? lastMatchScore : 0;
        return appId;
    }

    // ---------- Otros nombres del juego, leídos de sus archivos ----------
    // Si el nombre de la carpeta no da resultado: nombre de producto del .exe, el propio .exe,
    // la carpeta <Juego>_Data de Unity, package.json de NW.js/Electron y el recibo de itch.io.
    static readonly HashSet<string> GenericNames = new HashSet<string> {
        "nw", "nwjs", "electron", "unity", "unityplayer", "godot", "godotengine", "game", "games", "launcher", "app", "application",
        "player", "main", "start", "play", "default", "bootstrap", "chromium", "html5", "ue4", "ue5", "unrealengine", "win64", "win32",
        "windows", "release", "build", "index", "nodewebkit", "gamemaker", "rpgmaker", "rpgmv", "rpgmz", "construct", "renpy", "love"
    };

    static List<string> AltNames(string id, GameEntry g)
    {
        var found = new List<string>();
        string dir = GameDir(id);
        if (!Directory.Exists(dir)) return found;
        try {
            if (g.Exe != null) {
                string exe = Path.Combine(dir, g.Exe);
                if (File.Exists(exe)) {
                    try { var vi = FileVersionInfo.GetVersionInfo(exe); found.Add(vi.ProductName); found.Add(vi.FileDescription); } catch { }
                    found.Add(Path.GetFileNameWithoutExtension(exe));
                    foreach (var d in Directory.GetDirectories(Path.GetDirectoryName(exe), "*_Data")) found.Add(Path.GetFileName(d).Substring(0, Path.GetFileName(d).Length - 5));
                }
            }
            foreach (var rel in new[] { "package.json", @"resources\app\package.json", @"package.nw\package.json", @"www\package.json" }) {
                string pj = Path.Combine(dir, rel);
                if (!File.Exists(pj) || new FileInfo(pj).Length > 200000) continue;
                try {
                    var json = Json.DeserializeObject(File.ReadAllText(pj, Encoding.UTF8)) as Dictionary<string, object>;
                    found.Add(Str(json, "productName")); found.Add(Str(Dict(json, "window"), "title")); found.Add(Str(json, "name"));
                } catch { }
            }
            string receipt = Path.Combine(dir, @".itch\receipt.json.gz");
            if (File.Exists(receipt)) {
                try {
                    using (var fs = File.OpenRead(receipt))
                    using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Decompress))
                    using (var sr = new StreamReader(gz, Encoding.UTF8)) {
                        var json = Json.DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                        found.Insert(0, Str(Dict(json, "game"), "title"));   // el más fiable: va primero
                    }
                } catch { }
            }
        } catch { }
        string folderNorm = Norm(PrettyName(id));
        var seen = new HashSet<string> { folderNorm, Norm(g.Title) };
        var result = new List<string>();
        foreach (var raw in found) {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string n = raw.Replace('-', ' ').Replace('_', ' ').Trim();
            string k = Norm(n);
            if (k.Length < 3 || GenericNames.Contains(k) || !seen.Add(k)) continue;
            result.Add(n);
            if (result.Count >= 3) break;
        }
        return result;
    }

    // ---------- SteamGridDB (solo portada, último recurso) ----------
    // Clave de MelloDream, incluida de serie. ClaveSteamGridDB= en el .ini la sustituye si se pone otra.
    const string DefaultSgdbKey = "43329a6cd9518a1338e5a7900f4782a7";
    static string SgdbKeyInUse { get { return cfg.SgdbKey != "" ? cfg.SgdbKey : DefaultSgdbKey; } }
    static Dictionary<string, object> SgdbGet(string path)
    {
        using (var wc = NewClient()) {
            wc.Headers[HttpRequestHeader.Authorization] = "Bearer " + SgdbKeyInUse;
            return (Dictionary<string, object>)Json.DeserializeObject(wc.DownloadString("https://www.steamgriddb.com/api/v2" + path));
        }
    }

    static string SgdbImage(string term, string who, double min = 0.5)
    {
        string clean, noEdition;
        var terms = SearchTerms(term, out clean, out noEdition).Take(3).ToList();
        try {
            Dictionary<string, object> best = null; double bestScore = 0;
            foreach (var t in terms) {
                var res = SgdbGet("/search/autocomplete/" + Uri.EscapeDataString(t));
                foreach (var d in ((res.ContainsKey("data") ? res["data"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>()) {
                    double s = Math.Max(Likeness(Str(d, "name"), noEdition), Likeness(Str(d, "name"), clean));
                    if (s > bestScore) { bestScore = s; best = d; }
                }
                if (bestScore >= 0.99) break;
            }
            if (best == null || bestScore < min) { if (min < 0.99) Warn(who + "tampoco en SteamGridDB" + (best != null ? " (lo más parecido: \"" + Str(best, "name") + "\")" : "")); return null; }
            string gameId = Str(best, "id");
            var grids = SgdbGet("/grids/game/" + gameId + "?dimensions=460x215,920x430");
            var first = ((grids.ContainsKey("data") ? grids["data"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>().FirstOrDefault();
            string url = Str(first, "url");
            if (url == null) { Warn(who + "SteamGridDB tiene \"" + Str(best, "name") + "\" pero sin portada horizontal"); return null; }
            string ext = Path.GetExtension(url.Split('?')[0]).ToLowerInvariant();
            if (!ImageExts.Contains(ext)) ext = ".png";
            string file = "sgdb_" + gameId + ext;
            using (var wc = NewClient()) wc.DownloadFile(url, Path.Combine(ImgDir, file));
            Log("INFO", who + "portada de SteamGridDB (\"" + Str(best, "name") + "\")");
            return file;
        } catch (Exception ex) {
            var we = ex as WebException; var resp = we != null ? we.Response as HttpWebResponse : null;
            if (resp != null && resp.StatusCode == HttpStatusCode.Unauthorized) Error(who + "SteamGridDB rechaza la clave (¿desactivada o mal copiada?)");
            else Warn(who + "fallo en SteamGridDB: " + ex.GetType().Name + ": " + ex.Message);
        }
        return null;
    }

    // ---------- Corrección a mano desde la ficha ----------
    // ✎ Corregir: se elige el juego de Steam (o se pega su enlace o AppID) y se descargan su portada y su ficha.
    static object SetAppId(string id, bool passed, string value)
    {
        value = (value ?? "").Trim();
        string appId = null;
        var m = Regex.Match(value, @"/app/(\d{1,10})");
        if (!m.Success) m = Regex.Match(value, @"^(\d{1,10})$");
        if (m.Success) appId = m.Groups[1].Value;
        else if (IsGog(value) || IsEpic(value) || value == NoStore) appId = value;
        else if (Regex.IsMatch(value, @"store\.epicgames\.com/", RegexOptions.IgnoreCase)) {
            // Enlace de Epic: store.epicgames.com/es-ES/p/<slug> → se busca el slug en egdata
            var e2 = Regex.Match(value, @"store\.epicgames\.com/(?:[a-z]{2}(?:-[a-z]{2})?/)?p/([a-z0-9-]+)", RegexOptions.IgnoreCase);
            if (!e2.Success) return new { ok = false, error = "Ese enlace de Epic no es la página de un juego" };
            string slug = e2.Groups[1].Value.ToLowerInvariant();
            try {
                var hit = EpicSearch(slug.Replace('-', ' '), 20).FirstOrDefault(o => string.Equals(Str(o, "productSlug"), slug, StringComparison.OrdinalIgnoreCase));
                if (hit != null) appId = "epic:" + Str(hit, "id").ToLowerInvariant();
            } catch (Exception ex) { return new { ok = false, error = "No pude consultar Epic: " + ex.Message }; }
            if (appId == null) return new { ok = false, error = "No encuentro ese juego en Epic" };
        }
        else {
            // Enlace de GOG: gog.com/es/game/<slug> → se busca el slug en el catálogo
            var g2 = Regex.Match(value, @"gog\.com/(?:[a-z]{2}(?:-[a-z]{2})?/)?game/([a-z0-9_]+)", RegexOptions.IgnoreCase);
            if (g2.Success) {
                string slug = g2.Groups[1].Value.ToLowerInvariant();
                try {
                    var hit = GogSearch(slug.Replace('_', ' '), 10).FirstOrDefault(x => string.Equals(Str(x, "slug"), slug, StringComparison.OrdinalIgnoreCase));
                    if (hit != null) appId = "gog:" + Str(hit, "id");
                } catch (Exception ex) { return new { ok = false, error = "No pude consultar GOG: " + ex.Message }; }
                if (appId == null) return new { ok = false, error = "No encuentro ese juego en GOG" };
            }
        }
        if (appId == null) return new { ok = false, error = "Pega un enlace de Steam, GOG o Epic, o un AppID de Steam (solo números)" };
        if (passed) {
            string key = Norm(id); PassedEntry p;
            if (!db.Passed.TryGetValue(key, out p)) { p = new PassedEntry(); db.Passed[key] = p; }
            p.AppId = appId; p.Img = null; p.ImageTried = false;
        } else {
            GameEntry g; if (!db.Games.TryGetValue(id, out g)) return new { ok = false, error = "Juego desconocido" };
            if (g.Steam && !Regex.IsMatch(appId, @"^\d{1,10}$")) return new { ok = false, error = "Este juego se abre con Steam: necesita su AppID de Steam" };
            g.AppId = appId; g.Img = null; g.ImageTried = false;
            if (appId == NoStore && !g.CustomTitle) g.Title = PrettyName(id);   // vuelve al nombre de la carpeta (el de la tienda era de otro juego)
        }
        Log("INFO", "[" + id + "] Corregido a mano: " + (appId == NoStore ? "no está en ninguna tienda" : StoreLabel(appId) + " " + appId));
        FetchImage(id, passed, true);   // portada y nombre de la tienda
        return new { ok = true, state = State() };
    }

    // 🖼 Imagen propia: para juegos que no están en Steam o cuya portada no gusta.
    static readonly string[] ImageExts = { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
    static object CustomImage(string id, bool passed)
    {
        string file = PickImageFile();
        if (file == null) return new { cancelled = true };
        if (!ImageExts.Contains(Path.GetExtension(file).ToLowerInvariant())) return new { ok = false, error = "Elige una imagen JPG, PNG, WEBP o GIF" };
        if (new FileInfo(file).Length > 20 * 1024 * 1024) return new { ok = false, error = "La imagen es demasiado grande (máx. 20 MB)" };
        lock (Lock) {
            GameEntry g = null; PassedEntry p = null;
            if (passed) { string key = Norm(id); if (!db.Passed.TryGetValue(key, out p)) { p = new PassedEntry(); db.Passed[key] = p; } }
            else if (!db.Games.TryGetValue(id, out g)) return new { ok = false, error = "Juego desconocido" };
            string old = passed ? p.Img : g.Img;
            // Nombre nuevo cada vez: así la ventana no muestra la imagen anterior guardada en caché
            string name = "propia_" + new string(Norm(id).Take(40).ToArray()) + "_" + DateTime.Now.Ticks + Path.GetExtension(file).ToLowerInvariant();
            try { File.Copy(file, Path.Combine(ImgDir, name)); }
            catch (Exception ex) { Error("[" + id + "] Imagen propia: " + ex.Message); return new { ok = false, error = "No pude copiar la imagen: " + ex.Message }; }
            if (old != null && old.StartsWith("propia_")) try { File.Delete(Path.Combine(ImgDir, old)); } catch { }
            if (passed) { p.Img = name; p.ImageTried = true; } else { g.Img = name; g.ImageTried = true; }
            SaveDb();
            Log("INFO", "[" + id + "] Imagen propia: " + file);
            return new { ok = true, state = State() };
        }
    }

    static string PickImageFile()
    {
        string result = null;
        var t = new Thread(() => {
            using (var owner = new System.Windows.Forms.Form {
                TopMost = true, ShowInTaskbar = false, FormBorderStyle = System.Windows.Forms.FormBorderStyle.None,
                StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen, Size = new System.Drawing.Size(1, 1), Opacity = 0 })
            using (var dlg = new System.Windows.Forms.OpenFileDialog {
                Title = "Elige la imagen del juego", Filter = "Imágenes|*.jpg;*.jpeg;*.png;*.webp;*.gif" }) {
                owner.Show(); owner.Activate();
                if (dlg.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK) result = dlg.FileName;
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        return result;
    }

    static WebClient NewClient()
    {
        var wc = new WebClient { Encoding = Encoding.UTF8 };
        wc.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 Aurora";
        return wc;
    }

    static Dictionary<string, object> GetJson(string url)
    {
        using (var wc = NewClient())
            return (Dictionary<string, object>)Json.DeserializeObject(wc.DownloadString(url));
    }

    static string PrettyJson(string json)
    {
        var sb = new StringBuilder(); int indent = 0; bool inStr = false, escaped = false;
        for (int i = 0; i < json.Length; i++) {
            char c = json[i];
            if (inStr) {   // dentro de un texto: \" no lo cierra, pero \\" sí (título que acaba en barra invertida)
                sb.Append(c);
                if (escaped) escaped = false; else if (c == '\\') escaped = true; else if (c == '"') inStr = false;
                continue;
            }
            if (c == '"') { inStr = true; sb.Append(c); continue; }
            switch (c) {
                case '{': case '[': sb.Append(c).Append('\n').Append(' ', ++indent * 2); break;
                case '}': case ']': sb.Append('\n').Append(' ', --indent * 2).Append(c); break;
                case ',': sb.Append(c).Append('\n').Append(' ', indent * 2); break;
                case ':': sb.Append(": "); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }
}
