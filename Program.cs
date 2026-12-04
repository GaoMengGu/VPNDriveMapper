using System;
using System.Threading;
using System.Windows.Forms;

namespace VPNDriveMapper
{
    static class Program
    {
        private static Mutex _mutex;

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length == 3 && args[0] == "--apply-update")
            {
                try { Services.UpdateManager.ApplyUpdate(args[1], int.Parse(args[2])); }
                catch (Exception ex) { MessageBox.Show("更新未完成，原程序已保留：" + ex.Message, "更新失败"); }
                return;
            }
            bool createdNew;
            _mutex = new Mutex(true, "VPNDriveMapper_SingleInstance", out createdNew);

            if (!createdNew)
            {
                MessageBox.Show("程序已在运行中", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayApplicationContext());
        }
    }
}
