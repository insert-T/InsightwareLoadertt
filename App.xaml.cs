using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace InsightwareLoader
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += OnDispatcherException;
        }

        // A single failed action must never kill the loader: log the exception
        // to a file, tell the user in one generic line, keep running.
        private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs args)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "InsightwareLoader");
                Directory.CreateDirectory(dir);
                File.AppendAllText(
                    Path.Combine(dir, "crash.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " +
                    args.Exception.GetType().Name + ": " + args.Exception.Message + Environment.NewLine +
                    args.Exception.StackTrace + Environment.NewLine + Environment.NewLine);
            }
            catch
            {
                // Logging must never throw.
            }

            MessageBox.Show(
                "Непредвиденная ошибка — действие отменено, лоадер продолжает работать.",
                "Insightware Loader",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            args.Handled = true;
        }
    }
}
