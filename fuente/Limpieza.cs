// Ayudante de la sección Limpieza del Monitor del PC.
// Medir y Borrar trabajan solo dentro de la carpeta que se les da y NUNCA siguen enlaces ni
// uniones (reparse points): una unión dentro de Temp que apunte a otra carpeta no se toca.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public static class Limpiador
{
    static bool EsEnlace(FileSystemInfo i) { return (i.Attributes & FileAttributes.ReparsePoint) != 0; }

    // Documentos, fotos, v\u00EDdeos, copias y mundos: aunque est\u00E9n en una carpeta temporal, pueden ser del usuario.
    static readonly HashSet<string> PERSONALES = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".doc", ".docx", ".odt", ".rtf", ".pdf", ".xls", ".xlsx", ".ods", ".csv", ".ppt", ".pptx", ".odp", ".epub", ".md",
        ".jpg", ".jpeg", ".png", ".heic", ".raw", ".cr2", ".nef", ".psd", ".xcf", ".svg", ".blend", ".kra", ".webp", ".gif",
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".mp3", ".wav", ".flac", ".m4a", ".ogg", ".zip", ".rar", ".7z", ".tar", ".gz",
        ".java", ".py", ".js", ".ts", ".cs", ".cpp", ".ps1", ".nbt", ".schem", ".schematic", ".litematic", ".mca", ".kdbx", ".pst", ".key", ".pem", ".txt", ".jar", ".iso", ".bak", ".sav" };
    static readonly HashSet<string> MARCAS = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".git", "package.json", "build.gradle", "pom.xml", "Cargo.toml", "pyproject.toml", "level.dat", "instance.cfg" };

    // Solo se limpia dentro de estas carpetas. Si una variable de Windows (TEMP...) apunta a otro sitio, no se toca nada.
    public static bool Permitida(string ruta)
    {
        if (string.IsNullOrEmpty(ruta) || ruta.Length <= 3 || ruta[1] != ':') return false;
        string r = ruta.TrimEnd('\\'), n = r.Substring(r.LastIndexOf('\\') + 1).ToLowerInvariant(), l = r.ToLowerInvariant();
        bool ok = n == "temp" || n == "tmp" || n == "reportarchive" || n == "reportqueue" || n == "crashdumps" || n == "dxcache" || n == "glcache" || n == "nv_cache" || n == "d3dscache"
            || l.EndsWith(@"\softwaredistribution\download") || l.EndsWith(@"\deliveryoptimization\cache") || l.EndsWith(@"\nvidia corporation\downloader") || l == @"c:\nvidia";
        if (!ok) return false;
        // ni la carpeta ni ninguna de las de arriba puede ser un enlace a otro sitio
        for (var d = new DirectoryInfo(r); d != null && d.Parent != null; d = d.Parent) if (d.Exists && EsEnlace(d)) return false;
        return true;
    }
    // Viejo de verdad: ni escrito NI CREADO hace poco (lo reci\u00E9n extra\u00EDdo de un zip conserva la fecha de escritura antigua)
    static bool Vale(FileInfo f, DateTime limite, bool respetar)
    {
        if (f.LastWriteTime > limite || f.CreationTime > limite) return false;
        return !respetar || !PERSONALES.Contains(f.Extension);
    }
    static bool EsProyecto(FileSystemInfo[] items) { foreach (var i in items) if (MARCAS.Contains(i.Name)) return true; return false; }

    // [bytes, archivos] que se podr\u00EDan borrar. respetar = no contar documentos, fotos, v\u00EDdeos ni proyectos
    public static long[] Medir(string ruta, double edadHoras, bool respetar)
    {
        long[] r = Recorrer(ruta, edadHoras, respetar, false); return new long[] { r[0], r[1] };
    }
    // Borra los archivos viejos y luego las subcarpetas que queden vac\u00EDas (la carpeta ra\u00EDz no se borra).
    // Los archivos en uso se saltan. [liberados, borrados, fallidos]
    public static long[] Borrar(string ruta, double edadHoras, bool respetar) { return Recorrer(ruta, edadHoras, respetar, true); }

    static long[] Recorrer(string ruta, double edadHoras, bool respetar, bool borrar)
    {
        long bytes = 0, ok = 0, mal = 0;
        if (!Permitida(ruta) || !Directory.Exists(ruta)) return new long[] { 0, 0, 0 };
        DateTime limite = DateTime.Now.AddHours(-edadHoras);
        var orden = new List<DirectoryInfo>();
        var pila = new Stack<DirectoryInfo>(); pila.Push(new DirectoryInfo(ruta));
        while (pila.Count > 0)
        {
            var d = pila.Pop(); FileSystemInfo[] items;
            try { items = d.GetFileSystemInfos(); } catch { continue; }
            if (respetar && orden.Count > 0 && EsProyecto(items)) continue;   // proyecto o mundo dentro de temporales: entero fuera
            orden.Add(d);
            foreach (var i in items)
            {
                try
                {
                    if (EsEnlace(i)) continue;
                    var di = i as DirectoryInfo;
                    if (di != null) { pila.Push(di); continue; }
                    var fi = (FileInfo)i; if (!Vale(fi, limite, respetar)) continue;
                    long tam = fi.Length;
                    if (borrar)
                    {
                        if ((fi.Attributes & (FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.Hidden)) != 0) fi.Attributes = FileAttributes.Normal;
                        fi.Delete();
                    }
                    bytes += tam; ok++;
                }
                catch { mal++; }
            }
        }
        // subcarpetas vac\u00EDas y viejas, de las m\u00E1s profundas a las de arriba; la ra\u00EDz se queda. Delete() no es recursivo.
        if (borrar) for (int k = orden.Count - 1; k >= 1; k--)
        {
            try { if (orden[k].CreationTime <= limite && !orden[k].EnumerateFileSystemInfos().Any()) orden[k].Delete(); } catch { }
        }
        return new long[] { bytes, ok, mal };
    }
}
