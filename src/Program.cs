using System;
using System.Windows.Forms;

namespace ADBFileTransfer
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args != null && args.Length >= 2 && args[0] == "--send")
            {
                Application.Run(new QuickSendForm(args[1]));
                return;
            }
            Application.Run(new MainForm());
        }
    }
}
