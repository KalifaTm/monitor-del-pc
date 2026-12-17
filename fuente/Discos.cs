// Ayudante de las secciones «Qué ocupa sitio» y «Duplicados» del Monitor del PC.
// Regla de oro: ante la duda, el archivo NO se toca.
//  - El análisis solo lee, con prioridad baja, y nunca entra en enlaces ni uniones.
//  - Nada se borra de forma definitiva: los archivos van a la Papelera de Windows. Si Windows fuera a borrarlo
//    de verdad (no cabe, unidad sin papelera...), se cancela.
//  - Antes de mover un archivo se comprueba que sigue siendo el mismo que se analizó, y en los duplicados se
//    compara byte a byte con la copia que se queda, que permanece bloqueada mientras tanto.
// Compatible con C# 5 (el compilador de Windows PowerShell 5.1).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

public class ArchivoD
{
    public int I; public string Ruta; public long Bytes; public long Mod;   // Mod = FILETIME UTC
    public uint Vol; public ulong Idx; public string Prot; public bool Fuera;
    public long ModMs { get { return (Mod - 116444736000000000L) / 10000; } }
}
public class VaciaD { public int I; public string Ruta; public bool Fuera; public List<string> Dentro = new List<string>(); }

static class Nativo
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct FIND_DATA
    {
        public uint Attr; public uint CreLo, CreHi, AccLo, AccHi, ModLo, ModHi; public uint TamHi, TamLo; public uint Tag, Res1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Nombre;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Corto;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct FILE_INFO { public uint Attr, CreLo, CreHi, AccLo, AccHi, ModLo, ModHi, Vol, TamHi, TamLo, Enlaces, IdxHi, IdxLo; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr FindFirstFileExW(string ruta, int nivel, out FIND_DATA d, int op, IntPtr filtro, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool FindNextFileW(IntPtr h, out FIND_DATA d);
    [DllImport("kernel32.dll")] public static extern bool FindClose(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string ruta, uint acceso, uint compartir, IntPtr seg, uint crear, uint flags, IntPtr plantilla);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetFileInformationByHandle(SafeFileHandle h, out FILE_INFO i);
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] public static extern bool SetThreadPriority(IntPtr h, int p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool GetVolumeNameForVolumeMountPointW(string punto, System.Text.StringBuilder nombre, int largo);
    [StructLayout(LayoutKind.Sequential)] public struct RBINFO { public int cb; public long Bytes; public long Num; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHQueryRecycleBinW(string raiz, ref RBINFO i);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHCreateItemFromParsingName(string ruta, IntPtr bc, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    public const uint ATTR_DIR = 0x10, ATTR_SYS = 0x4, ATTR_REPARSE = 0x400;
    // sin conexión / se descarga al abrir (OneDrive y similares)
    public const uint ATTR_NUBE = 0x1000 | 0x40000 | 0x400000;
    public static string Larga(string r) { return r.StartsWith(@"\\") ? r : @"\\?\" + r; }
    public static long Par(uint hi, uint lo) { return ((long)hi << 32) | lo; }

    // Lista una carpeta sin límite de 260 caracteres. null = no se puede leer.
    public static List<FIND_DATA> Listar(string carpeta)
    {
        var l = new List<FIND_DATA>(); FIND_DATA d;
        IntPtr h = FindFirstFileExW(Larga(carpeta).TrimEnd('\\') + @"\*", 1, out d, 0, IntPtr.Zero, 2);
        if (h == new IntPtr(-1)) return Marshal.GetLastWin32Error() == 2 ? l : null;
        try
        {
            do { if (d.Nombre != "." && d.Nombre != "..") l.Add(d); } while (FindNextFileW(h, out d));
            if (Marshal.GetLastWin32Error() != 18) return null;   // se cortó a medias: no fiarse de la lista
        }
        finally { FindClose(h); }
        return l;
    }
    // Abre para leer el archivo en sí, nunca el destino de un enlace.
    public static SafeFileHandle Abrir(string ruta, bool dejaMover, bool dejaEscribir)
    {
        uint comp = 1u | (dejaMover ? 4u : 0u) | (dejaEscribir ? 2u : 0u);
        return CreateFileW(ruta, 0x80000000u, comp, IntPtr.Zero, 3, 0x00200000u | 0x08000000u, IntPtr.Zero);
    }
}

// Qué no se ofrece nunca para borrar: Windows, programas, juegos, proyectos y datos de aplicaciones.
public static class Proteccion
{
    static readonly HashSet<string> RAIZ = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "Recovery", "System Volume Information",
        "$Recycle.Bin", "$WinREAgent", "$SysReset", "Boot", "EFI", "PerfLogs", "MSOCache", "Config.Msi", "Documents and Settings" };
    static readonly Dictionary<string, string> NOMBRE = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
        { "AppData", "datos de programas" }, { "Application Data", "datos de programas" }, { ".git", "proyecto" }, { ".svn", "proyecto" }, { "node_modules", "proyecto" },
        { ".gradle", "proyecto" }, { ".m2", "proyecto" }, { ".cargo", "proyecto" }, { ".rustup", "proyecto" }, { ".nuget", "proyecto" }, { ".vscode", "proyecto" }, { "venv", "proyecto" }, { ".venv", "proyecto" },
        { "steamapps", "juego" }, { "SteamLibrary", "juego" }, { "Steam", "juego" }, { "Epic Games", "juego" }, { "Riot Games", "juego" }, { "XboxGames", "juego" }, { "WindowsApps", "programa" },
        { "GOG Games", "juego" }, { "EA Games", "juego" }, { "Ubisoft", "juego" }, { "My Games", "partidas guardadas" }, { "Saved Games", "partidas guardadas" }, { "saves", "partidas guardadas" },
        { ".minecraft", "juego" }, { "instances", "juego" }, { "mods", "juego" }, { "resourcepacks", "juego" }, { "shaderpacks", "juego" }, { "plugins", "programa" }, { "config", "configuración" } };
    static readonly HashSet<string> MARCAS = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".git", "package.json", "build.gradle", "build.gradle.kts", "settings.gradle", "pom.xml", "Cargo.toml", "gradlew", "CMakeLists.txt", "pyproject.toml", "requirements.txt", "server.properties", "unins000.exe" };
    static readonly HashSet<string> EXT = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".sys", ".dll", ".pst", ".ost", ".vhd", ".vhdx", ".vmdk", ".vdi", ".kdbx", ".wallet", ".lnk", ".url", ".ini", ".drv", ".mui", ".efi", ".wim", ".esd" };

    static readonly HashSet<string> NORMALES = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "Desktop", "Documents", "Downloads", "Pictures", "Music", "Videos", "OneDrive", "Favorites", "Links", "Contacts", "Searches", "3D Objects",
        "Escritorio", "Documentos", "Descargas", "Imágenes", "Música", "Vídeos" };
    // raíz de unidad, C:\Users, el perfil y sus carpetas normales: una dll suelta ahí no protege todo lo de dentro.
    // Cualquier otra carpeta del perfil (C:\Users\yo\miproyecto) sí se mira por dentro.
    public static bool EsSuelta(string ruta)
    {
        var p = ruta.TrimEnd('\\').Split('\\');
        if (p.Length == 1) return true;
        return p[1].Equals("Users", StringComparison.OrdinalIgnoreCase) && (p.Length <= 3 || (p.Length == 4 && NORMALES.Contains(p[3])));
    }
    public static string PorNombre(string padre, string nombre)
    {
        if (padre.Length <= 3 && RAIZ.Contains(nombre)) return "carpeta de Windows o de programas";
        string m; if (NOMBRE.TryGetValue(nombre, out m)) return m;
        return null;
    }
    internal static string PorContenido(string carpeta, List<Nativo.FIND_DATA> items)
    {
        if (EsSuelta(carpeta)) return null;
        foreach (var d in items)
        {
            if (MARCAS.Contains(d.Nombre) || d.Nombre.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)) return "proyecto";
            if (d.Nombre.Equals("level.dat", StringComparison.OrdinalIgnoreCase) || d.Nombre.Equals("instance.cfg", StringComparison.OrdinalIgnoreCase)) return "juego";
            if ((d.Attr & Nativo.ATTR_DIR) == 0 && d.Nombre.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return "carpeta de un programa";
        }
        return null;
    }
    public static string PorArchivo(string nombre, uint attr)
    {
        if ((attr & Nativo.ATTR_REPARSE) != 0) return "enlace o archivo especial";
        if ((attr & Nativo.ATTR_NUBE) != 0) return "está en la nube";
        if ((attr & Nativo.ATTR_SYS) != 0) return "archivo del sistema";
        string e; try { e = Path.GetExtension(nombre); } catch { return "nombre raro"; }
        if (EXT.Contains(e)) return "tipo de archivo delicado";
        if (nombre.EndsWith(".") || nombre.EndsWith(" ")) return "nombre raro";
        return null;
    }
    // Motivo por el que una CARPETA está protegida, mirando todas las de arriba. 'desde' = solo mira por debajo de esa (pruebas)
    public static string DeCarpeta(string carpeta, string desde)
    {
        string c = carpeta.TrimEnd('\\');
        while (c != null && c.Length > 3)
        {
            if (desde != null && c.Equals(desde.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return null;
            string padre = Path.GetDirectoryName(c); if (padre == null) return "ruta rara";
            string m = PorNombre(padre, Path.GetFileName(c)); if (m != null) return m;
            if ((File.GetAttributes(c) & FileAttributes.ReparsePoint) != 0) return "está dentro de un enlace";
            var items = Nativo.Listar(c); if (items == null) return "no se puede comprobar su carpeta";
            m = PorContenido(c, items); if (m != null) return m;
            c = padre;
        }
        return null;
    }
}

public class Explorador
{
    public string Raiz, Id, Error; public int Profundidad = 6;
    public long MinGrande = 50L << 20, MinDup = 1L << 20; public int MaxGrandes = 300; public double DiasVacias = 7;
    public string BasePruebas;   // solo para las pruebas automáticas: no mirar protecciones por encima de esta carpeta
    public long Archivos, Bytes, Inaccesibles, DupHechos, DupTotal, DupSobra, Fin;
    public volatile string Actual = "", DupEstado = "nada";
    public volatile bool Terminado, Cortado, Cancelar, Pausa, DupOcupado;
    public Dictionary<string, long> Tamanos = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> Sueltos = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<string>> Hijos = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    public List<ArchivoD> Grandes = new List<ArchivoD>(); public List<VaciaD> Vacias = new List<VaciaD>();
    public List<List<ArchivoD>> Grupos = new List<List<ArchivoD>>();
    List<ArchivoD> candidatos = new List<ArchivoD>(); int siguiente = 1;

    public Explorador(string raiz) { Raiz = Norm(raiz); Id = Guid.NewGuid().ToString("N").Substring(0, 10); }
    public static string Norm(string r)
    {
        r = r.Trim(); if (r.Length >= 2 && r.Length <= 3 && r[1] == ':') return r.Substring(0, 2) + "\\";
        return r.TrimEnd('\\');
    }
    static long Ahora() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds; }
    void Esperar() { while (Pausa && !Cancelar) Thread.Sleep(250); }
    // modo «segundo plano» de Windows: prioridad mínima de procesador y de disco
    static void Suave(bool si) { Nativo.SetThreadPriority(Nativo.GetCurrentThread(), si ? 0x00010000 : 0x00020000); }
    static void Hilo(ThreadStart f) { var t = new Thread(f, 16 << 20); t.IsBackground = true; t.Start(); }

    public void Lanzar() { Hilo(delegate { Ejecutar(); }); }
    public bool LanzarDuplicados()
    {
        if (!Terminado || Cortado || DupOcupado) return false;
        DupOcupado = true; Cancelar = false; DupEstado = "buscando"; Hilo(delegate { BuscarDuplicados(); });
        return true;
    }

    public void Ejecutar()
    {
        Suave(true);
        try { bool vacia; Recorrer(Raiz, 0, Proteccion.DeCarpeta(Raiz, BasePruebas), DateTime.MaxValue, false, out vacia); }
        catch (Exception e) { Error = e.Message; Cancelar = true; }
        finally
        {
            Grandes = Grandes.OrderByDescending(a => a.Bytes).Take(MaxGrandes).ToList();
            Fin = Ahora(); Cortado = Cancelar; Terminado = true; Suave(false);
        }
    }

    // vacia = toda la rama está vacía Y se puede ofrecer para quitar
    long Recorrer(string ruta, int nivel, string prot, DateTime creada, bool rara, out bool vacia)
    {
        vacia = false; if (Cancelar) return 0; Esperar();
        if (nivel <= 2) Actual = ruta;
        long total = 0, sueltos = 0; bool algo = false;
        var hijos = nivel < Profundidad ? new List<string>() : null;
        var items = Nativo.Listar(ruta);
        if (items == null) { Inaccesibles++; algo = true; items = new List<Nativo.FIND_DATA>(); }
        if (prot == null) prot = Proteccion.PorContenido(ruta, items);
        int vaciasAntes = Vacias.Count;
        foreach (var d in items)
        {
            if (Cancelar) { algo = true; break; }
            string r = ruta.EndsWith("\\") ? ruta + d.Nombre : ruta + "\\" + d.Nombre;
            bool reparse = (d.Attr & Nativo.ATTR_REPARSE) != 0;
            if (reparse && (d.Tag & 0x20000000) != 0) { algo = true; continue; }   // uniones y enlaces: no se entra ni se cuentan
            if ((d.Attr & Nativo.ATTR_DIR) != 0)
            {
                string p = prot ?? Proteccion.PorNombre(ruta, d.Nombre); if (p == null && reparse) p = "carpeta de la nube";
                bool v; var cre = DateTime.FromFileTimeUtc(Nativo.Par(d.CreHi, d.CreLo));
                total += Recorrer(r, nivel + 1, p, cre, (d.Attr & 0x6) != 0, out v); if (!v) algo = true;
                if (hijos != null) hijos.Add(r);
                continue;
            }
            algo = true;
            long b = Nativo.Par(d.TamHi, d.TamLo); total += b; sueltos += b; Archivos++; Bytes += b;
            if (b < MinGrande && (b < MinDup || prot != null)) continue;
            string pa = prot ?? Proteccion.PorArchivo(d.Nombre, d.Attr);
            var a = new ArchivoD { I = siguiente++, Ruta = r, Bytes = b, Mod = Nativo.Par(d.ModHi, d.ModLo), Prot = pa };
            if (b >= MinGrande) { Grandes.Add(a); if (Grandes.Count > MaxGrandes * 20) Grandes = Grandes.OrderByDescending(x => x.Bytes).Take(MaxGrandes).ToList(); }
            if (pa == null && b >= MinDup) candidatos.Add(a);
        }
        if (!algo && prot == null && nivel >= 1 && !rara && ruta.Length < 240 && !EsConocida(ruta) && creada < DateTime.UtcNow.AddDays(-DiasVacias))
        {
            // solo se ofrece la de más arriba: las de dentro (vacías también) se quitan con ella
            vacia = true; var v = new VaciaD { Ruta = ruta };
            for (int k = vaciasAntes; k < Vacias.Count; k++) { v.Dentro.AddRange(Vacias[k].Dentro); v.Dentro.Add(Vacias[k].Ruta); }
            Vacias.RemoveRange(vaciasAntes, Vacias.Count - vaciasAntes); v.I = siguiente++; Vacias.Add(v);
        }
        if (nivel <= Profundidad) { Tamanos[ruta] = total; if (hijos != null) { Hijos[ruta] = hijos; Sueltos[ruta] = sueltos; } }
        return total;
    }
    static bool EsConocida(string ruta)   // C:\Users\yo\Música vacía es normal: no se ofrece
    {
        var p = ruta.Split('\\'); return p.Length <= 2 || (p[1].Equals("Users", StringComparison.OrdinalIgnoreCase) && p.Length <= 4);
    }

    // ---------- duplicados: mismo tamaño -> principio y final iguales -> SHA-256 del archivo entero ----------
    void BuscarDuplicados()
    {
        Suave(true); string fin = "cancelado";
        try
        {
            Grupos = new List<List<ArchivoD>>(); DupHechos = 0; DupTotal = 0; DupSobra = 0;
            var fase1 = new List<List<ArchivoD>>();
            foreach (var g in candidatos.Where(a => !a.Fuera).GroupBy(a => a.Bytes).Where(g => g.Count() > 1))
            {
                if (Cancelar) return; Esperar();
                var vistos = new HashSet<string>(); var sinRepes = new List<ArchivoD>();
                // dos nombres del mismo archivo (enlaces duros) no son duplicados
                foreach (var a in g) { if (Identificar(a) && vistos.Add(a.Vol + ":" + a.Idx)) sinRepes.Add(a); }
                if (sinRepes.Count > 1) fase1.Add(sinRepes);
            }
            var fase2 = new List<List<ArchivoD>>();
            foreach (var g in fase1)
            {
                if (Cancelar) return; Esperar();
                fase2.AddRange(g.Select(a => new { a, h = Huella(a, false) }).Where(x => x.h != null).GroupBy(x => x.h).Where(x => x.Count() > 1).Select(x => x.Select(y => y.a).ToList()));
            }
            DupTotal = fase2.Sum(g => g.Sum(a => a.Bytes));
            var listos = new List<List<ArchivoD>>(); long sobra = 0;
            foreach (var g in fase2)
            {
                var con = g.Select(a => new { a, h = Huella(a, true) }).ToList(); if (Cancelar) return;
                foreach (var x in con.Where(c => c.h != null).GroupBy(c => c.h).Where(c => c.Count() > 1))
                { var l = x.Select(y => y.a).OrderBy(y => y.Mod).ToList(); listos.Add(l); sobra += l[0].Bytes * (l.Count - 1); }
            }
            Grupos = listos.OrderByDescending(g => g[0].Bytes * (g.Count - 1)).ToList(); DupSobra = sobra; fin = "listo";
        }
        catch (Exception e) { Error = e.Message; }
        finally { DupEstado = fin; DupOcupado = false; Suave(false); }
    }
    // ---------- guardar y recuperar el análisis (para no repetirlo) ----------
    // Un archivo por unidad. Al usar un análisis guardado no se confía en él: antes de mover nada se vuelve a comprobar cada archivo.
    const string MARCA = "pcmon-analisis-1";
    public static string Volumen(string ruta)   // por si otra unidad tiene ahora esa letra
    {
        var sb = new System.Text.StringBuilder(64); return Nativo.GetVolumeNameForVolumeMountPointW(Path.GetPathRoot(ruta), sb, 64) ? sb.ToString() : "";
    }
    void Cabeza(BinaryWriter w) { w.Write(MARCA); w.Write(Raiz); w.Write(Volumen(Raiz)); w.Write(Id); w.Write(Fin); w.Write(Archivos); w.Write(Bytes); }
    // raíz, unidad, id, fin, archivos, bytes
    static object[] LeerCabeza(BinaryReader b)
    {
        if (b.ReadString() != MARCA) throw new InvalidDataException("no es un análisis guardado");
        return new object[] { b.ReadString(), b.ReadString(), b.ReadString(), b.ReadInt64(), b.ReadInt64(), b.ReadInt64() };
    }
    public static object[] Cabecera(string archivo)
    {
        using (var f = File.OpenRead(archivo)) using (var b = new BinaryReader(f, System.Text.Encoding.UTF8)) return LeerCabeza(b);
    }
    public void Guardar(string archivo)
    {
        if (!Terminado || Cortado || DupOcupado || Error != null) throw new InvalidOperationException("el análisis no está completo");
        string tmp = archivo + ".tmp";
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var c = new BinaryWriter(f, System.Text.Encoding.UTF8); Cabeza(c); c.Flush();
            using (var z = new GZipStream(f, CompressionLevel.Fastest, true)) using (var bf = new BufferedStream(z, 1 << 16)) using (var w = new BinaryWriter(bf, System.Text.Encoding.UTF8))
            {
                Cabeza(w); w.Write(Inaccesibles); w.Write(siguiente);
                var num = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                w.Write(Tamanos.Count); long s;
                foreach (var t in Tamanos) { num[t.Key] = num.Count; w.Write(t.Key); w.Write(t.Value); w.Write(Sueltos.TryGetValue(t.Key, out s) ? s : -1L); }
                w.Write(Hijos.Count);
                foreach (var h in Hijos) { var l = h.Value.Where(num.ContainsKey).ToList(); w.Write(num[h.Key]); w.Write(l.Count); foreach (var x in l) w.Write(num[x]); }
                bool dup = DupEstado == "listo"; var grupos = dup ? Grupos : new List<List<ArchivoD>>();
                var todos = Grandes.Concat(candidatos).Concat(grupos.SelectMany(g => g)).Distinct().ToList(); var pos = new Dictionary<ArchivoD, int>();
                w.Write(todos.Count);
                foreach (var a in todos) { pos[a] = pos.Count; w.Write(a.I); w.Write(a.Ruta); w.Write(a.Bytes); w.Write(a.Mod); w.Write(a.Vol); w.Write(a.Idx); w.Write(a.Prot ?? ""); w.Write(a.Fuera); }
                foreach (var l in new[] { Grandes, candidatos }) { w.Write(l.Count); foreach (var a in l) w.Write(pos[a]); }
                w.Write(dup); w.Write(dup ? DupTotal : 0L); w.Write(dup ? DupSobra : 0L);
                w.Write(grupos.Count); foreach (var g in grupos) { w.Write(g.Count); foreach (var a in g) w.Write(pos[a]); }
                w.Write(Vacias.Count); foreach (var v in Vacias) { w.Write(v.I); w.Write(v.Ruta); w.Write(v.Fuera); w.Write(v.Dentro.Count); foreach (var d in v.Dentro) w.Write(d); }
                w.Write(MARCA);
            }
            f.Flush(true);
        }
        if (File.Exists(archivo)) File.Replace(tmp, archivo, null); else File.Move(tmp, archivo);   // nunca queda uno a medias
    }
    public static Explorador Cargar(string archivo)
    {
        using (var f = File.OpenRead(archivo))
        {
            var fuera = LeerCabeza(new BinaryReader(f, System.Text.Encoding.UTF8));
            using (var z = new GZipStream(f, CompressionMode.Decompress)) using (var bf = new BufferedStream(z, 1 << 16)) using (var b = new BinaryReader(bf, System.Text.Encoding.UTF8))
            {
                var c = LeerCabeza(b); if (!c.SequenceEqual(fuera)) throw new InvalidDataException("el análisis guardado está dañado");
                var e = new Explorador((string)c[0]); e.Id = (string)c[2]; e.Fin = (long)c[3]; e.Archivos = (long)c[4]; e.Bytes = (long)c[5];
                string hoy = Volumen(e.Raiz); if (hoy != "" && (string)c[1] != "" && hoy != (string)c[1]) throw new InvalidDataException("esa letra es ahora de otro disco");
                e.Inaccesibles = b.ReadInt64(); e.siguiente = b.ReadInt32();
                int n = b.ReadInt32(); var carpetas = new List<string>();
                for (int i = 0; i < n; i++) { string r = b.ReadString(); carpetas.Add(r); e.Tamanos[r] = b.ReadInt64(); long s = b.ReadInt64(); if (s >= 0) e.Sueltos[r] = s; }
                n = b.ReadInt32();
                for (int i = 0; i < n; i++) { string r = carpetas[b.ReadInt32()]; int k = b.ReadInt32(); var l = new List<string>(); for (int j = 0; j < k; j++) l.Add(carpetas[b.ReadInt32()]); e.Hijos[r] = l; }
                n = b.ReadInt32(); var todos = new List<ArchivoD>();
                for (int i = 0; i < n; i++)
                {
                    var a = new ArchivoD { I = b.ReadInt32(), Ruta = b.ReadString(), Bytes = b.ReadInt64(), Mod = b.ReadInt64(), Vol = b.ReadUInt32(), Idx = b.ReadUInt64() };
                    string p = b.ReadString(); a.Prot = p == "" ? null : p; a.Fuera = b.ReadBoolean(); todos.Add(a);
                }
                foreach (var l in new[] { e.Grandes, e.candidatos }) { n = b.ReadInt32(); for (int i = 0; i < n; i++) l.Add(todos[b.ReadInt32()]); }
                bool dup = b.ReadBoolean(); e.DupTotal = e.DupHechos = b.ReadInt64(); e.DupSobra = b.ReadInt64(); if (dup) e.DupEstado = "listo";
                n = b.ReadInt32(); for (int i = 0; i < n; i++) { int k = b.ReadInt32(); var g = new List<ArchivoD>(); for (int j = 0; j < k; j++) g.Add(todos[b.ReadInt32()]); e.Grupos.Add(g); }
                n = b.ReadInt32();
                for (int i = 0; i < n; i++) { var v = new VaciaD { I = b.ReadInt32(), Ruta = b.ReadString(), Fuera = b.ReadBoolean() }; int k = b.ReadInt32(); for (int j = 0; j < k; j++) v.Dentro.Add(b.ReadString()); e.Vacias.Add(v); }
                if (b.ReadString() != MARCA || b.BaseStream.ReadByte() != -1) throw new InvalidDataException("el análisis guardado está dañado");   // llegar al final obliga a comprobar la suma del gzip
                e.Terminado = true; return e;
            }
        }
    }
    // lo movido o devuelto después de guardar el análisis (por si el monitor se cerró antes de volver a guardarlo)
    public void Ajustar(string[] rutas, bool[] fuera)
    {
        var d = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase); for (int i = 0; i < rutas.Length; i++) d[rutas[i]] = fuera[i];
        bool f; foreach (var a in Grandes.Concat(candidatos)) if (d.TryGetValue(a.Ruta, out f)) a.Fuera = f;
        foreach (var v in Vacias) if (d.TryGetValue(v.Ruta, out f)) v.Fuera = f;
    }

    static bool Identificar(ArchivoD a)
    {
        using (var h = Nativo.Abrir(Nativo.Larga(a.Ruta), true, true))
        {
            Nativo.FILE_INFO i; if (h.IsInvalid || !Nativo.GetFileInformationByHandle(h, out i)) return false;
            a.Vol = i.Vol; a.Idx = ((ulong)i.IdxHi << 32) | i.IdxLo;
            return Nativo.Par(i.TamHi, i.TamLo) == a.Bytes && Nativo.Par(i.ModHi, i.ModLo) == a.Mod && (i.Attr & Nativo.ATTR_REPARSE) == 0;
        }
    }
    string Huella(ArchivoD a, bool entera)
    {
        try
        {
            using (var h = Nativo.Abrir(Nativo.Larga(a.Ruta), true, true))
            {
                if (h.IsInvalid) return null;
                using (var f = new FileStream(h, FileAccess.Read, 4096)) using (var sha = new SHA256Cng())
                {
                    var buf = new byte[1 << 20];
                    if (!entera)
                    {
                        int n = Leer(f, buf, 65536); sha.TransformBlock(buf, 0, n, buf, 0);
                        if (a.Bytes > 131072) f.Seek(-65536, SeekOrigin.End);
                        n = Leer(f, buf, 65536); sha.TransformFinalBlock(buf, 0, n);
                    }
                    else
                    {
                        long tot = 0; int n;
                        while ((n = Leer(f, buf, buf.Length)) > 0) { if (Cancelar) return null; Esperar(); sha.TransformBlock(buf, 0, n, buf, 0); tot += n; DupHechos += n; }
                        sha.TransformFinalBlock(buf, 0, 0); if (tot != a.Bytes) return null;
                    }
                    return BitConverter.ToString(sha.Hash);
                }
            }
        }
        catch { return null; }
    }
    static int Leer(Stream f, byte[] buf, int max) { int t = 0, n; while (t < max && (n = f.Read(buf, t, max - t)) > 0) t += n; return t; }

    public object[][] HijosDe(string ruta, int max)
    {
        List<string> h; if (!Hijos.TryGetValue(Norm(ruta), out h)) return null;
        return h.Select(x => new object[] { x, Tamanos.ContainsKey(x) ? Tamanos[x] : 0L }).OrderByDescending(x => (long)x[1]).Take(max).ToArray();
    }

    // ---------- mover a la Papelera (solo lo que salió en ESTE análisis, por su número) ----------
    public Resultado BorrarGrandes(int[] ids)
    {
        var r = new Resultado();
        foreach (int i in ids.Distinct())
        {
            var a = Grandes.FirstOrDefault(x => x.I == i); if (a == null) { r.Fallo("#" + i, "no está en el análisis"); continue; }
            Mover(a, null, r);
        }
        return r;
    }
    public Resultado BorrarDuplicados(int[] ids)
    {
        var r = new Resultado(); var pedidos = new HashSet<int>(ids); var usados = new HashSet<int>();
        foreach (var g in Grupos)
        {
            var quitar = g.Where(a => pedidos.Contains(a.I)).ToList(); if (quitar.Count == 0) continue;
            foreach (var a in quitar) usados.Add(a.I);
            var quedan = g.Where(a => !pedidos.Contains(a.I) && !a.Fuera).ToList();
            if (quedan.Count == 0) { foreach (var a in quitar) r.Fallo(a.Ruta, "no se puede quitar: no quedaría ninguna copia"); continue; }
            foreach (var a in quitar) Mover(a, quedan, r);
        }
        foreach (int i in pedidos) if (!usados.Contains(i)) r.Fallo("#" + i, "no está en la lista de duplicados");
        return r;
    }
    // un archivo o carpeta vuelve a su sitio: se puede elegir otra vez (al moverlo se vuelve a comprobar todo)
    public void Devuelto(string ruta)
    {
        foreach (var a in Grandes.Concat(candidatos)) if (a.Ruta.Equals(ruta, StringComparison.OrdinalIgnoreCase)) a.Fuera = false;
        foreach (var v in Vacias) if (v.Ruta.Equals(ruta, StringComparison.OrdinalIgnoreCase)) v.Fuera = false;
    }
    void Mover(ArchivoD a, List<ArchivoD> copias, Resultado r)
    {
        SafeFileHandle h = null, hc = null;
        try
        {
            string m = Comprobar(a, out h); if (m != null) { r.Fallo(a.Ruta, m); return; }
            if (copias != null)
            {
                bool igual = false;
                foreach (var c in copias)
                {
                    if (hc != null) { hc.Dispose(); hc = null; }
                    // la copia que se queda: abierta sin dejar que nadie la escriba, mueva ni borre hasta terminar
                    if (!MismoArchivo(c, false, out hc)) continue;
                    if (c.Vol == a.Vol && c.Idx == a.Idx) continue;
                    if (Iguales(h, hc, a.Bytes)) { igual = true; break; }
                }
                if (!igual) { r.Fallo(a.Ruta, "no se ha podido confirmar que quede otra copia idéntica"); return; }
            }
            m = Papelera.SinSitio(a.Ruta, a.Bytes); if (m != null) { r.Fallo(a.Ruta, m); return; }
            string nuevo; m = Papelera.Enviar(a.Ruta, a.Bytes, out nuevo);
            if (m != null)
            {
                // salió de su sitio pero algo no cuadra: se apunta igual, para poder restaurarlo desde aquí
                if (nuevo != null && !File.Exists(a.Ruta)) { a.Fuera = true; r.Movidos.Add(new object[] { a.Ruta, nuevo, a.Bytes }); }
                r.Fallo(a.Ruta, m); return;
            }
            a.Fuera = true; r.Ok++; r.Bytes += a.Bytes; r.Movidos.Add(new object[] { a.Ruta, nuevo, a.Bytes });
        }
        catch (Exception e) { r.Fallo(a.Ruta, e.Message); }
        finally { if (h != null) h.Dispose(); if (hc != null) hc.Dispose(); }
    }
    static bool MismoArchivo(ArchivoD a, bool dejaMover, out SafeFileHandle h)
    {
        h = Nativo.Abrir(a.Ruta.Length < 248 ? a.Ruta : Nativo.Larga(a.Ruta), dejaMover, false); if (h.IsInvalid) return false;
        Nativo.FILE_INFO i; if (!Nativo.GetFileInformationByHandle(h, out i)) return false;
        ulong idx = ((ulong)i.IdxHi << 32) | i.IdxLo;
        if (a.Idx == 0) { a.Vol = i.Vol; a.Idx = idx; }
        return idx == a.Idx && i.Vol == a.Vol && Nativo.Par(i.TamHi, i.TamLo) == a.Bytes && Nativo.Par(i.ModHi, i.ModLo) == a.Mod
            && (i.Attr & (Nativo.ATTR_REPARSE | Nativo.ATTR_DIR | Nativo.ATTR_NUBE)) == 0;
    }
    string Comprobar(ArchivoD a, out SafeFileHandle h)
    {
        h = null;
        if (a.Fuera) return "ya está en la Papelera";
        if (a.Prot != null) return "protegido: " + a.Prot;
        if (a.Ruta.Length >= 248) return "la ruta es demasiado larga para la Papelera";
        if (a.Ruta.Split('\\').Any(p => p.EndsWith(".") || p.EndsWith(" "))) return "nombre raro";
        if (!File.Exists(a.Ruta)) return "ya no existe";
        string m = Proteccion.DeCarpeta(Path.GetDirectoryName(a.Ruta), BasePruebas) ?? Proteccion.PorArchivo(Path.GetFileName(a.Ruta), (uint)File.GetAttributes(a.Ruta));
        if (m != null) return "protegido: " + m;
        if (!MismoArchivo(a, true, out h)) return h.IsInvalid ? "está en uso o sin permiso" : "ha cambiado desde el análisis";
        return null;
    }
    static bool Iguales(SafeFileHandle x, SafeFileHandle y, long bytes)
    {
        // los FileStream no se cierran a propósito: cerrarían los manejadores, que hacen de bloqueo
        var a = new FileStream(x, FileAccess.Read, 4096); var b = new FileStream(y, FileAccess.Read, 4096);
        GC.SuppressFinalize(a); GC.SuppressFinalize(b);
        a.Seek(0, SeekOrigin.Begin); b.Seek(0, SeekOrigin.Begin);
        var p = new byte[1 << 20]; var q = new byte[1 << 20]; long t = 0;
        while (true)
        {
            int n = Leer(a, p, p.Length), k = Leer(b, q, q.Length); if (n != k) return false; if (n == 0) return t == bytes;
            for (int i = 0; i < n; i++) if (p[i] != q[i]) return false;
            t += n;
        }
    }
    public Resultado BorrarVacias(int[] ids)
    {
        var r = new Resultado();
        foreach (int i in ids.Distinct())
        {
            var v = Vacias.FirstOrDefault(x => x.I == i); if (v == null || v.Fuera) { r.Fallo("#" + i, "no está en el análisis"); continue; }
            string m = null; var hechas = new List<string>();
            try
            {
                m = Proteccion.DeCarpeta(v.Ruta, BasePruebas);
                if (m == null)
                    foreach (var c in v.Dentro.OrderByDescending(x => x.Length).Concat(new[] { v.Ruta }))
                    {
                        if ((File.GetAttributes(c) & FileAttributes.ReparsePoint) != 0) { m = "es un enlace"; break; }
                        Directory.Delete(c, false);   // no recursivo: si tiene algo dentro, Windows se niega
                        hechas.Add(c);
                    }
            }
            catch (IOException) { m = "ya no está vacía o está en uso"; }
            catch (Exception e) { m = e.Message; }
            if (hechas.Count > 0) r.Carpetas.Add(hechas);
            if (m == null) { v.Fuera = true; r.Ok++; } else r.Fallo(v.Ruta, m);
        }
        return r;
    }
}

public class Resultado
{
    public int Ok, Mal; public long Bytes;
    public List<string[]> Detalle = new List<string[]>();
    public List<object[]> Movidos = new List<object[]>();          // ruta, sitio en la Papelera, bytes
    public List<List<string>> Carpetas = new List<List<string>>();
    public void Fallo(string ruta, string motivo) { Mal++; Detalle.Add(new[] { ruta, motivo }); }
}

// ---------- Papelera de Windows (IFileOperation) ----------
[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItem
{
    void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    void GetParent(out IShellItem p);
    void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string nombre);
    void GetAttributes(uint mascara, out uint attr);
    void Compare(IShellItem psi, uint hint, out int orden);
}
[ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAvisos
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int hr);
    [PreserveSig] int PreRenameItem(uint f, IShellItem i, [MarshalAs(UnmanagedType.LPWStr)] string n);
    [PreserveSig] int PostRenameItem(uint f, IShellItem i, [MarshalAs(UnmanagedType.LPWStr)] string n, int hr, IShellItem nuevo);
    [PreserveSig] int PreMoveItem(uint f, IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n);
    [PreserveSig] int PostMoveItem(uint f, IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n, int hr, IShellItem nuevo);
    [PreserveSig] int PreCopyItem(uint f, IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n);
    [PreserveSig] int PostCopyItem(uint f, IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n, int hr, IShellItem nuevo);
    [PreserveSig] int PreDeleteItem(uint f, IShellItem i);
    [PreserveSig] int PostDeleteItem(uint f, IShellItem i, int hr, IShellItem nuevo);
    [PreserveSig] int PreNewItem(uint f, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n);
    [PreserveSig] int PostNewItem(uint f, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n, [MarshalAs(UnmanagedType.LPWStr)] string t, uint a, int hr, IShellItem nuevo);
    [PreserveSig] int UpdateProgress(uint total, uint hecho);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}
[ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOperacion
{
    void Advise(IAvisos s, out uint cookie);
    void Unadvise(uint cookie);
    void SetOperationFlags(uint f);
    void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string m);
    void SetProgressDialog(IntPtr d);
    void SetProperties(IntPtr p);
    void SetOwnerWindow(IntPtr h);
    void ApplyPropertiesToItem(IShellItem i);
    void ApplyPropertiesToItems(IntPtr i);
    void RenameItem(IShellItem i, [MarshalAs(UnmanagedType.LPWStr)] string n, IAvisos s);
    void RenameItems(IntPtr i, [MarshalAs(UnmanagedType.LPWStr)] string n);
    void MoveItem(IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n, IAvisos s);
    void MoveItems(IntPtr i, IShellItem d);
    void CopyItem(IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n, IAvisos s);
    void CopyItems(IntPtr i, IShellItem d);
    void DeleteItem(IShellItem i, IAvisos s);
    void DeleteItems(IntPtr i);
    void NewItem(IShellItem d, uint a, [MarshalAs(UnmanagedType.LPWStr)] string n, [MarshalAs(UnmanagedType.LPWStr)] string t, IAvisos s);
    [PreserveSig] int PerformOperations();
    void GetAnyOperationsAborted(out bool a);
}
// Vigila la operación: si Windows va a borrar sin pasar por la Papelera, la para. Cualquier otra cosa que no sea borrar, también.
class Vigia : IAvisos
{
    public string Nuevo; public int Hr = -1; public bool Definitivo;
    const int ABORTAR = unchecked((int)0x80004004);
    public int PreDeleteItem(uint f, IShellItem i) { if ((f & 0x80) == 0) { Definitivo = true; return ABORTAR; } return 0; }
    public int PostDeleteItem(uint f, IShellItem i, int hr, IShellItem nuevo)
    {
        Hr = hr; if (hr >= 0 && nuevo != null) { try { string s; nuevo.GetDisplayName(0x80058000, out s); Nuevo = s; } catch { } }
        return 0;
    }
    public int StartOperations() { return 0; }
    public int FinishOperations(int hr) { return 0; }
    public int PreRenameItem(uint f, IShellItem i, string n) { return ABORTAR; }
    public int PostRenameItem(uint f, IShellItem i, string n, int hr, IShellItem x) { return 0; }
    public int PreMoveItem(uint f, IShellItem i, IShellItem d, string n) { return ABORTAR; }
    public int PostMoveItem(uint f, IShellItem i, IShellItem d, string n, int hr, IShellItem x) { return 0; }
    public int PreCopyItem(uint f, IShellItem i, IShellItem d, string n) { return ABORTAR; }
    public int PostCopyItem(uint f, IShellItem i, IShellItem d, string n, int hr, IShellItem x) { return 0; }
    public int PreNewItem(uint f, IShellItem d, string n) { return ABORTAR; }
    public int PostNewItem(uint f, IShellItem d, string n, string t, uint a, int hr, IShellItem x) { return 0; }
    public int UpdateProgress(uint t, uint h) { return 0; }
    public int ResetTimer() { return 0; }
    public int PauseTimer() { return 0; }
    public int ResumeTimer() { return 0; }
}

public static class Papelera
{
    // Windows elimina lo más antiguo de la Papelera cuando se llena: si no cabe, no se mueve nada.
    public static string SinSitio(string ruta, long bytes)
    {
        string raiz = ruta.Substring(0, 3);
        if (new DriveInfo(raiz).DriveType != DriveType.Fixed) return "esa unidad no tiene Papelera";
        foreach (var k in new[] { Registry.CurrentUser, Registry.LocalMachine })
            using (var p = k.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer"))
                if (p != null && Convert.ToInt64(p.GetValue("NoRecycleFiles", 0)) != 0) return "la Papelera está desactivada en Windows";
        var sb = new System.Text.StringBuilder(64);
        if (!Nativo.GetVolumeNameForVolumeMountPointW(raiz, sb, 64)) return "no se puede consultar la Papelera de " + raiz;
        string s = sb.ToString(); string guid = s.Substring(s.IndexOf('{')).TrimEnd('\\');
        long max;
        using (var v = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + guid))
        {
            if (v != null && Convert.ToInt64(v.GetValue("NukeOnDelete", 0)) != 0) return "la Papelera de " + raiz + " está desactivada";
            object o = v == null ? null : v.GetValue("MaxCapacity");
            max = o != null ? Convert.ToInt64(o) << 20 : new DriveInfo(raiz).TotalSize / 20;   // por defecto, ~5 %
        }
        var i = new Nativo.RBINFO(); i.cb = Marshal.SizeOf(typeof(Nativo.RBINFO));
        if (Nativo.SHQueryRecycleBinW(raiz, ref i) != 0) return "no se puede consultar la Papelera de " + raiz;
        if (i.Bytes + bytes > max - (max / 50))
            return string.Format("no cabe en la Papelera de {0} (tiene {1:0.0} GB de {2:0.0}): vacíala o hazla más grande en Windows", raiz, i.Bytes / 1073741824.0, max / 1073741824.0);
        return null;
    }
    // [bytes, elementos] de la Papelera de todas las unidades
    public static long[] Contenido()
    {
        var i = new Nativo.RBINFO(); i.cb = Marshal.SizeOf(typeof(Nativo.RBINFO));
        return Nativo.SHQueryRecycleBinW(null, ref i) == 0 ? new long[] { i.Bytes, i.Num } : new long[] { 0, 0 };
    }
    // null = movido; si no, el motivo. Nunca borra de forma definitiva.
    public static string Enviar(string ruta, long bytes, out string nuevo)
    {
        string n = null, mal = null;
        var t = new Thread(delegate()
        {
            object op = null; uint cookie;
            try
            {
                op = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
                var o = (IOperacion)op; var v = new Vigia();
                // sin ventanas | deshacer (Papelera) | sin confirmación | sin errores en pantalla | sin arrastrar carpetas «_archivos» | reciclar al borrar | parar al primer error
                o.SetOperationFlags(0x0004 | 0x0040 | 0x0010 | 0x0400 | 0x2000 | 0x00080000 | 0x00100000);
                IShellItem item; Guid iid = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
                int hr = Nativo.SHCreateItemFromParsingName(ruta, IntPtr.Zero, ref iid, out item);
                if (hr < 0) { mal = "Windows no encuentra el archivo"; return; }
                o.Advise(v, out cookie); o.DeleteItem(item, null);
                hr = o.PerformOperations(); n = v.Nuevo;
                if (v.Definitivo) mal = "no se ha tocado: Windows lo habría borrado sin pasar por la Papelera";
                else if (File.Exists(ruta)) mal = "Windows no ha podido moverlo (0x" + (hr < 0 ? hr : v.Hr).ToString("X8") + ")";
                else if (n == null) mal = "ya no está en su sitio, pero Windows no ha dicho dónde: búscalo en la Papelera";
                else if (!File.Exists(n) || new FileInfo(n).Length != bytes) mal = "movido, pero no se ha podido comprobar en la Papelera (" + n + ")";
            }
            catch (Exception e) { mal = e.Message; }
            finally { if (op != null) Marshal.FinalReleaseComObject(op); }
        });
        t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start(); t.Join();
        nuevo = n; return mal;
    }
    // Dónde está en la Papelera un archivo que salió de 'ruta' (el más reciente), leyendo las fichas $I de Windows. null = no está. Solo lee.
    public static string Buscar(string ruta, long bytes)
    {
        string dir = ruta.Substring(0, 3) + "$Recycle.Bin\\" + System.Security.Principal.WindowsIdentity.GetCurrent().User.Value, mejor = null; long cuando = 0;
        if (!Directory.Exists(dir)) return null;
        foreach (var f in Directory.GetFiles(dir, "$I*"))
        {
            try
            {
                var d = File.ReadAllBytes(f); if (d.Length < 30 || BitConverter.ToInt64(d, 8) != bytes) continue;
                string p = BitConverter.ToInt64(d, 0) == 2 ? System.Text.Encoding.Unicode.GetString(d, 28, d.Length - 28) : System.Text.Encoding.Unicode.GetString(d, 24, d.Length - 24);
                int fin = p.IndexOf('\0'); if (fin >= 0) p = p.Substring(0, fin);
                string r = Path.Combine(dir, "$R" + Path.GetFileName(f).Substring(2)); long t = BitConverter.ToInt64(d, 16);
                if (p.Equals(ruta, StringComparison.OrdinalIgnoreCase) && t >= cuando && File.Exists(r) && new FileInfo(r).Length == bytes) { mejor = r; cuando = t; }
            }
            catch { }
        }
        return mejor;
    }
    // Devuelve un archivo a su sitio. Nunca pisa nada.
    public static string Restaurar(string enPapelera, string ruta, long bytes)
    {
        if (enPapelera.IndexOf(@":\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) != 1 || char.ToUpper(enPapelera[0]) != char.ToUpper(ruta[0])) return "registro no válido";
        if (!File.Exists(enPapelera) || new FileInfo(enPapelera).Length != bytes) return "ya no está en la Papelera";
        if (File.Exists(ruta) || Directory.Exists(ruta)) return "ya hay algo con ese nombre en su sitio";
        Directory.CreateDirectory(Path.GetDirectoryName(ruta));
        File.Move(enPapelera, ruta);   // misma unidad: es un cambio de nombre; falla si el destino existe
        string f = Path.GetFileName(enPapelera);
        if (f.StartsWith("$R")) try { File.Delete(Path.Combine(Path.GetDirectoryName(enPapelera), "$I" + f.Substring(2))); } catch { }   // solo la ficha de la Papelera
        return null;
    }
}
