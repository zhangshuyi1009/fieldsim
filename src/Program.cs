using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("FieldSim 工业设备仿真器")]
[assembly: AssemblyProduct("FieldSim")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
namespace FieldSim
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using(var single=new Mutex(true, @"Local\FieldSim.DeviceSimulator.1",out first))
            {
                if(!first) {MessageBox.Show("FieldSim 已打开，请切换到正在运行的窗口。","FieldSim");return;}
                try
                {
                    var configs=ConfigStore.Load();
                    using(var main=new MainForm(configs)) Application.Run(main);
                }
                catch(Exception ex)
                {
                    MessageBox.Show("无法打开工作台。\r\n"+ex.GetBaseException().Message+"\r\n\r\n配置文件位置\r\n"+ConfigStore.FileName,
                        "FieldSim",MessageBoxButtons.OK,MessageBoxIcon.Error);
                }
            }
        }
    }
}
