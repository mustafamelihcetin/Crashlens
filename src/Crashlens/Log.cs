using System.IO;

namespace Crashlens;

/// <summary>
/// Crashlens's own problems, for when something goes wrong: %LocalAppData%\Crashlens\log.txt, on this PC only,
/// never sent anywhere. Kept small: when it passes 256 KB the older half is dropped.
/// </summary>
static class Log
{
    static readonly object Gate = new();
    static string File => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Crashlens", "log.txt");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File)!);
                var info = new FileInfo(File);
                if (info.Exists && info.Length > 256 * 1024)
                {
                    var text = System.IO.File.ReadAllText(File);
                    System.IO.File.WriteAllText(File, text[(text.Length / 2)..]);
                }
                System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
