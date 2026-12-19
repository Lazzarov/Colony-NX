using System;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace ColonyNX;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            try
            {
                if (args is ["--build",var game,var zip])
                    new PackageBuilder(false,null,CancellationToken.None).Run(game,zip);
                else if (args is ["--export-runtime",var destination])
                    RuntimeBundle.Export(destination);
                else
                {
                    Console.Error.WriteLine("Usage: --build <game folder> <new ZIP> | --export-runtime <new host.zip>");
                    return 2;
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetBaseException().Message);
                return 1;
            }
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru"));
        return 0;
    }
}
