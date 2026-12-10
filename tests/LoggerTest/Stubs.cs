// Stand-ins for the parts of the app the logger uses (the test builds the logger's files on their own).
namespace LmuActiveReset
{
    public static class AppInfo
    {
        public static string ConfigDir => Path.Combine(Path.GetTempPath(), "lmu-logger-test");
        public static void Log(string text) => Console.WriteLine("LOG " + text);
        public static void OpenPath(string path, bool reveal = false) { }
    }
}
namespace LmuActiveReset.Reset
{
    public static class LapRecord
    {
        public sealed record Entry(double StartET);
        public static List<Entry> Between(DateTime a, DateTime b) => new();
    }
    public sealed class ResetSettings
    {
        public static void WriteAtomic(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text); }
    }
    public static class Sounds
    {
        public static void PlayTones((double Freq, double Dur)[] tones) { }
    }
}
