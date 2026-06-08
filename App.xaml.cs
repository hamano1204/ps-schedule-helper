using System.Windows;

namespace PsScheduleHelper;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
    public partial class App : Application
    {
        private void Application_DispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show($"アプリケーションで予期せぬエラーが発生しました:\n{e.Exception.Message}\n\n詳細:\n{e.Exception.StackTrace}", 
                            "致命的なエラー", MessageBoxButton.OK, MessageBoxImage.Error);
            
            e.Handled = true;
        }
    }

