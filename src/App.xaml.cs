using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace StickmanStrikes;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string game = e.Args.FirstOrDefault() ?? SaveCodec.DefaultGame;
        try
        {
            if (!File.Exists(Path.Combine(game, "speak.exe")))
            {
                var choose = new OpenFolderDialog { Title = "請選擇含 speak.exe 的原版安裝資料夾" };
                if (choose.ShowDialog() != true) { Shutdown(); return; }
                game = choose.FolderName;
            }
            var window = new MainWindow(new SaveCodec(game), e.Args.Skip(1).FirstOrDefault() ?? SaveCodec.DefaultFolder);
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "無法開啟修改器"); Shutdown(1); }
    }
}
