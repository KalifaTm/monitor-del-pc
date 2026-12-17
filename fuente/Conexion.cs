// Sección Conexión del Monitor del PC:
//  - Antena: lee la antena Starlink por grpc-web (http://192.168.100.1:9201), sin librerías: el
//    protobuf se decodifica a mano. Números de campo del .proto público de la antena (los que usa
//    starlink-grpc-tools), comprobados contra la antena real.
//  - PruebaRed: ping en reposo, durante una descarga y durante una subida (bufferbloat) + velocidad.
//  - Dns: tiempo de respuesta de varios servidores DNS con consultas UDP directas.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

public class CampoPb { public int W; public ulong V; public int Ini; public int Len; }

public static class Pb {
  public static ulong Varint(byte[] b, ref int i) {
    ulong v = 0; int sh = 0;
    while (i < b.Length) { byte x = b[i++]; v |= (ulong)(x & 0x7F) << sh; if ((x & 0x80) == 0) break; sh += 7; }
    return v;
  }
  public static Dictionary<int, List<CampoPb>> Leer(byte[] b, int ini, int fin) {
    var o = new Dictionary<int, List<CampoPb>>();
    int i = ini;
    while (i < fin) {
      ulong t = Varint(b, ref i); int f = (int)(t >> 3), w = (int)(t & 7);
      var c = new CampoPb { W = w };
      if (w == 0) c.V = Varint(b, ref i);
      else if (w == 1) { c.Ini = i; c.Len = 8; i += 8; }
      else if (w == 5) { c.Ini = i; c.Len = 4; i += 4; }
      else if (w == 2) { int n = (int)Varint(b, ref i); c.Ini = i; c.Len = n; i += n; }
      else break;
      if (i > fin) break;
      List<CampoPb> l; if (!o.TryGetValue(f, out l)) o[f] = l = new List<CampoPb>();
      l.Add(c);
    }
    return o;
  }
  public static CampoPb Uno(Dictionary<int, List<CampoPb>> m, int f) { List<CampoPb> l; return m != null && m.TryGetValue(f, out l) ? l[l.Count - 1] : null; }
  public static Dictionary<int, List<CampoPb>> Sub(byte[] b, Dictionary<int, List<CampoPb>> m, int f) { var c = Uno(m, f); return c != null && c.W == 2 ? Leer(b, c.Ini, c.Ini + c.Len) : null; }
  public static double? Num(byte[] b, Dictionary<int, List<CampoPb>> m, int f) {
    var c = Uno(m, f); if (c == null) return null;
    double v = c.W == 5 ? BitConverter.ToSingle(b, c.Ini) : c.W == 1 ? BitConverter.ToDouble(b, c.Ini) : c.W == 0 ? (double)c.V : double.NaN;
    return double.IsNaN(v) || double.IsInfinity(v) ? (double?)null : v;
  }
  public static string Texto(byte[] b, Dictionary<int, List<CampoPb>> m, int f) { var c = Uno(m, f); return c != null && c.W == 2 ? Encoding.UTF8.GetString(b, c.Ini, c.Len) : null; }
  public static float[] Floats(byte[] b, Dictionary<int, List<CampoPb>> m, int f) {
    var c = Uno(m, f); if (c == null || c.W != 2) return new float[0];
    var r = new float[c.Len / 4]; for (int k = 0; k < r.Length; k++) r[k] = BitConverter.ToSingle(b, c.Ini + k * 4); return r;
  }
}

public static class Antena {
  public const string Ip = "192.168.100.1";
  // Request{ <campo>: {} } por grpc-web; devuelve el mensaje Response (sin la trama) o null
  public static byte[] Pedir(int campo, int espera) {
    var msg = new List<byte>(); ulong t = (ulong)((campo << 3) | 2);
    do { byte x = (byte)(t & 0x7F); t >>= 7; if (t != 0) x |= 0x80; msg.Add(x); } while (t != 0);
    msg.Add(0);
    var cuerpo = new byte[5 + msg.Count]; cuerpo[4] = (byte)msg.Count; msg.CopyTo(cuerpo, 5);
    var req = (HttpWebRequest)WebRequest.Create("http://" + Ip + ":9201/SpaceX.API.Device.Device/Handle");
    req.Method = "POST"; req.ContentType = "application/grpc-web+proto"; req.Headers.Add("x-grpc-web", "1");
    req.Timeout = espera; req.ReadWriteTimeout = espera; req.Proxy = null; req.KeepAlive = false;
    using (var s = req.GetRequestStream()) s.Write(cuerpo, 0, cuerpo.Length);
    byte[] b;
    using (var r = req.GetResponse()) using (var rs = r.GetResponseStream()) using (var ms = new MemoryStream()) { rs.CopyTo(ms); b = ms.ToArray(); }
    if (b.Length < 5 || b[0] != 0) return null;
    int n = (b[1] << 24) | (b[2] << 16) | (b[3] << 8) | b[4];
    if (n <= 0 || 5 + n > b.Length) return null;
    var o = new byte[n]; Array.Copy(b, 5, o, 0, n); return o;
  }

  public static Dictionary<string, object> Estado(int espera) {
    var b = Pedir(1004, espera); if (b == null) return null;
    var top = Pb.Leer(b, 0, b.Length);
    var s = Pb.Sub(b, top, 2004); if (s == null) return null;
    var o = new Dictionary<string, object>();
    var info = Pb.Sub(b, s, 1);
    o["hardware"] = Pb.Texto(b, info, 2); o["firmware"] = Pb.Texto(b, info, 3); o["pais"] = Pb.Texto(b, info, 4);
    o["encendidaS"] = Pb.Num(b, Pb.Sub(b, s, 2), 1);
    o["perdida"] = Pb.Num(b, s, 1003) ?? 0;                 // fracción de pings perdidos (0..1)
    o["bajaBps"] = Pb.Num(b, s, 1007) ?? 0; o["subeBps"] = Pb.Num(b, s, 1008) ?? 0;
    o["latMs"] = Pb.Num(b, s, 1009);
    var ob = Pb.Sub(b, s, 1004);
    o["obstruido"] = Pb.Num(b, ob, 1) ?? 0;                 // fracción del cielo útil tapada
    o["obstruidoAhora"] = (Pb.Num(b, ob, 5) ?? 0) > 0;
    o["obstruccionValidaS"] = Pb.Num(b, ob, 4);
    o["azimut"] = Pb.Num(b, s, 1011); o["elevacion"] = Pb.Num(b, s, 1012);
    var al = Pb.Sub(b, s, 1027);
    o["inclinacion"] = Pb.Num(b, al, 3);
    var gps = Pb.Sub(b, s, 1015);
    o["gps"] = (Pb.Num(b, gps, 1) ?? 0) > 0; o["satelites"] = Pb.Num(b, gps, 2);
    o["ethMbps"] = Pb.Num(b, s, 1016);
    o["snrOk"] = (Pb.Num(b, s, 1018) ?? 0) > 0;
    o["router"] = Pb.Uno(s, 1040) != null;
    var alertas = new List<int>(); var am = Pb.Sub(b, s, 1005);
    if (am != null) foreach (var kv in am) foreach (var c in kv.Value) if (c.W == 0 && c.V != 0) { alertas.Add(kv.Key); break; }
    alertas.Sort(); o["alertas"] = alertas.ToArray();
    return o;
  }

  public static Dictionary<string, object> Historial(int espera) {
    var b = Pedir(1007, espera); if (b == null) return null;
    var top = Pb.Leer(b, 0, b.Length);
    var h = Pb.Sub(b, top, 2006); if (h == null) return null;
    double actual = Pb.Num(b, h, 1) ?? 0;
    var o = new Dictionary<string, object>();
    // búferes circulares de 1 muestra por segundo: la más antigua está en actual % n
    Func<int, double[]> serie = f => {
      var a = Pb.Floats(b, h, f); int n = a.Length; var r = new double[n]; if (n == 0) return r;
      int ini = (int)((long)actual % n);
      for (int k = 0; k < n; k++) { double v = a[(ini + k) % n]; r[k] = double.IsNaN(v) ? -1 : Math.Round(v, 3); }
      return r;
    };
    o["perdida"] = serie(1001); o["latMs"] = serie(1002); o["bajaBps"] = serie(1003); o["subeBps"] = serie(1004); o["vatios"] = serie(1010);
    var cortes = new List<Dictionary<string, object>>();
    // cortes desde que se encendió: mensaje 1011 con un campo 1 repetido por corte
    List<CampoPb> lc; var mc = Pb.Sub(b, h, 1011);
    if (mc != null && mc.TryGetValue(1, out lc)) foreach (var c in lc) {
      if (c.W != 2) continue;
      var m = Pb.Leer(b, c.Ini, c.Ini + c.Len);
      var x = new Dictionary<string, object>();
      x["causa"] = Pb.Num(b, m, 1); x["inicioMs"] = (Pb.Num(b, m, 3) ?? 0) / 1e6; x["durS"] = (Pb.Num(b, m, 4) ?? 0) / 1e9;
      cortes.Add(x);
    }
    o["cortes"] = cortes.ToArray();
    return o;
  }
}

public class PruebaRed {
  public volatile string Fase = "esperando";
  public volatile bool Terminada;
  public string Error;
  public string Destino = "1.1.1.1";
  public readonly List<int> PingReposo = new List<int>(), PingBajada = new List<int>(), PingSubida = new List<int>();
  public double BajadaMbps, SubidaMbps;
  public long BytesTotales;
  public DateTime Inicio;
  public int SegReposo = 8, SegCarga = 12;
  long bytes; volatile bool parar; volatile string ultimoError;
  readonly List<HttpWebRequest> peticiones = new List<HttpWebRequest>();

  public void Empezar() { Inicio = DateTime.Now; var t = new Thread(Ejecutar); t.IsBackground = true; t.Start(); }
  public void Cancelar() { parar = true; Abortar(); }

  void Ejecutar() {
    try {
      ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
      if (ServicePointManager.DefaultConnectionLimit < 16) ServicePointManager.DefaultConnectionLimit = 16;   // por defecto solo 2 a la vez por servidor
      Fase = "reposo"; Pings(PingReposo, SegReposo * 1000);
      if (!parar) { Fase = "bajada"; BajadaMbps = Carga(true, PingBajada); }
      if (!parar) { Fase = "subida"; SubidaMbps = Carga(false, PingSubida); }
    } catch (Exception e) { Error = e.Message; }
    finally { Abortar(); Fase = parar ? "cancelada" : "fin"; Terminada = true; }
  }

  void Pings(List<int> l, int ms) {
    var p = new Ping(); var sw = Stopwatch.StartNew();
    while (sw.ElapsedMilliseconds < ms && !parar) {
      long t0 = sw.ElapsedMilliseconds; int v = -1;
      try { var r = p.Send(Destino, 1500); if (r.Status == IPStatus.Success) v = (int)r.RoundtripTime; } catch { }
      lock (l) l.Add(v);
      int resto = 250 - (int)(sw.ElapsedMilliseconds - t0); if (resto > 0) Thread.Sleep(resto);
    }
  }

  void Abortar() { lock (peticiones) { foreach (var r in peticiones) try { r.Abort(); } catch { } peticiones.Clear(); } }

  double Carga(bool bajar, List<int> pings) {
    Interlocked.Exchange(ref bytes, 0);
    var fin = false; var hilos = new List<Thread>();
    for (int k = 0; k < 6; k++) {
      var t = new Thread(() => {
        var buf = new byte[65536];
        while (!fin && !parar) {
          try {
            if (bajar) {
              // menos de 100 MB por petición: Cloudflare rechaza (403) las más grandes
              var req = (HttpWebRequest)WebRequest.Create("https://speed.cloudflare.com/__down?bytes=50000000");
              req.Proxy = null; req.Timeout = 8000; req.ReadWriteTimeout = 8000;
              lock (peticiones) peticiones.Add(req);
              using (var r = req.GetResponse()) using (var s = r.GetResponseStream()) {
                int n; while (!fin && !parar && (n = s.Read(buf, 0, buf.Length)) > 0) Interlocked.Add(ref bytes, n);
              }
            } else {
              var req = (HttpWebRequest)WebRequest.Create("https://speed.cloudflare.com/__up");
              req.Proxy = null; req.Method = "POST"; req.Timeout = 8000; req.ReadWriteTimeout = 8000;
              req.ContentType = "application/octet-stream"; req.AllowWriteStreamBuffering = false; req.ContentLength = 50L * 1024 * 1024;
              lock (peticiones) peticiones.Add(req);
              using (var s = req.GetRequestStream()) {
                long enviado = 0;
                while (!fin && !parar && enviado < req.ContentLength) { int n = (int)Math.Min(buf.Length, req.ContentLength - enviado); s.Write(buf, 0, n); enviado += n; Interlocked.Add(ref bytes, n); }
              }
              if (!fin && !parar) using (var r = req.GetResponse()) { }
            }
          } catch (Exception ex) { if (!fin && !parar) { ultimoError = ex.Message; Thread.Sleep(300); } }
        }
      });
      t.IsBackground = true; t.Start(); hilos.Add(t);
    }
    // 2 s para que arranque la carga; luego se mide la velocidad y el ping durante el resto
    var sw = Stopwatch.StartNew();
    while (sw.ElapsedMilliseconds < 2000 && !parar) Thread.Sleep(50);
    long b0 = Interlocked.Read(ref bytes); double t0 = sw.Elapsed.TotalSeconds;
    Pings(pings, (SegCarga - 2) * 1000);
    long b1 = Interlocked.Read(ref bytes); double t1 = sw.Elapsed.TotalSeconds;
    fin = true; Abortar();
    foreach (var t in hilos) t.Join(3000);
    BytesTotales += Interlocked.Read(ref bytes);
    if (b1 == b0 && ultimoError != null) Error = (bajar ? "la descarga de prueba falló: " : "la subida de prueba falló: ") + ultimoError;
    return t1 > t0 ? Math.Round((b1 - b0) * 8 / (t1 - t0) / 1e6, 1) : 0;
  }

  public double Progreso() {
    double total = SegReposo + 2 * SegCarga, s = (DateTime.Now - Inicio).TotalSeconds;
    return Terminada ? 1 : Math.Min(0.99, s / total);
  }
  public int[] Copia(List<int> l) { lock (l) return l.ToArray(); }
}

public static class Dns {
  static readonly Random azar = new Random();
  // una consulta A por UDP; devuelve ms o -1 si no responde
  public static double Consultar(string servidor, string dominio, int espera) {
    try {
      var ip = IPAddress.Parse(servidor);
      var q = new List<byte>(); ushort id = (ushort)azar.Next(1, 65535);
      q.AddRange(new byte[] { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
      foreach (var parte in dominio.Split('.')) { var p = Encoding.ASCII.GetBytes(parte); q.Add((byte)p.Length); q.AddRange(p); }
      q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
      using (var u = new UdpClient(ip.AddressFamily)) {
        u.Client.ReceiveTimeout = espera;
        var sw = Stopwatch.StartNew();
        u.Send(q.ToArray(), q.Count, new IPEndPoint(ip, 53));
        while (sw.ElapsedMilliseconds < espera) {
          var desde = new IPEndPoint(IPAddress.Any, 0);
          var r = u.Receive(ref desde);
          if (r.Length >= 4 && r[0] == (byte)(id >> 8) && r[1] == (byte)id) {
            double ms = sw.Elapsed.TotalMilliseconds;
            return (r[3] & 0x0F) == 0 ? Math.Round(ms, 1) : -1;   // rcode distinto de 0 = fallo
          }
        }
      }
    } catch { }
    return -1;
  }
}
