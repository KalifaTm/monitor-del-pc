using System; using System.Threading;
static class P { static void Main() { Console.WriteLine("Application,ProcessID,FrameTime,Otra"); Console.Out.Flush(); try { for (int i = 0; ; i++) { Console.WriteLine("JuegoFalso.exe,123," + (i % 50 == 0 ? "40.0" : "10.0") + ",x"); if (i % 10 == 0) Console.Out.Flush(); Thread.Sleep(10); } } catch { } } }
