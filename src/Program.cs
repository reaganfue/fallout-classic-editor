using System;
using System.IO;
using System.Windows.Forms;

namespace FalloutItemEditor
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                string root = AppDomain.CurrentDomain.BaseDirectory;
                bool second = args.Length > 0 && String.Equals(args[0], "--fallout2", StringComparison.OrdinalIgnoreCase);
                int start = second ? 1 : 0;
                string game1 = Argument(args, start) ?? GameRoot(1);
                string game2 = Argument(args, start + 1) ?? GameRoot(2);
                string project1 = Argument(args, start + 2) ?? Path.Combine(root, "物品專案.json");
                string project2 = Argument(args, start + 3) ?? Path.Combine(root, "物品專案-二代.json");

                Application.Run(new MainForm(game1, null, project1, game2, project2, second ? 2 : 1));
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "Fallout 編輯器", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static string GameRoot(int number)
        {
            GameInstall found = GameInstall.Find(number, null, null, null);
            if (found != null)
                return found.GameRoot;

            string steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Steam", "steamapps", "common");
            return number == 1 ? Path.Combine(steam, "Fallout", "Fallout_ZH_Hant")
                : Path.Combine(steam, "Fallout 2", "Fallout2_ZH_Hant");
        }

        private static string Argument(string[] args, int index)
        {
            return index < args.Length && !String.IsNullOrWhiteSpace(args[index]) ? Path.GetFullPath(args[index]) : null;
        }
    }
}
