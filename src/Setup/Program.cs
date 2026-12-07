// LMU Active Reset Setup - (c) 2026 anonymous developer.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace LmuActiveReset.Setup
{
    internal static class Program
    {
        /// <summary>
        /// With the program inside (setup.exe): install or update.
        /// Without it ("Uninstall LMU Active Reset.exe" in the program folder): copy itself to the temp folder and
        /// start that copy with /uninstall "folder", so the program folder can be removed completely.
        /// </summary>
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool quiet = args.Any(a => a.Equals("/quiet", StringComparison.OrdinalIgnoreCase));
            // /update: started by the app's update button - waits for the app to close, then updates with the same options
            bool update = args.Any(a => a.Equals("/update", StringComparison.OrdinalIgnoreCase));
            int u = Array.FindIndex(args, a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
            try
            {
                if (u >= 0 && u + 1 < args.Length)
                {
                    Application.Run(new SetupForm(true, args[u + 1], quiet));
                    Installer.CleanUpTempCopy();
                    return 0;
                }
                if (!Installer.HasPayload)
                {
                    if (Installer.RelaunchFromTemp(args)) return 0;
                    string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                    Application.Run(new SetupForm(true, dir, quiet));
                    return 0;
                }
                Application.Run(new SetupForm(false, null, quiet) { AutoUpdate = update && !quiet });
                return 0;
            }
            catch (Exception e)
            {
                MessageBox.Show(e.Message, Installer.AppName + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
