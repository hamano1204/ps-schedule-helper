using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Task = System.Threading.Tasks.Task;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Microsoft.Win32.TaskScheduler;

namespace PsScheduleHelper
{
    public partial class MainWindow : Window
    {
        private readonly TaskSchedulerManager _manager = new TaskSchedulerManager();
        private readonly UIElement[] _managedControls;

        public MainWindow()
        {
            InitializeComponent();
            
            // 管理対象コントロールをまとめて一括操作できるように定義
            _managedControls = new UIElement[]
            {
                TxtTaskName, TxtScriptPath, RbCurrentUser, RbSpecificUser, TxtSpecificUser, PbSpecificPassword,
                CbTriggerType, DpStartDate, TxtStartTime, ChkMon, ChkTue, ChkWed, ChkThu, ChkFri, ChkSat, ChkSun,
                TxtRepetitionInterval, ChkRunAsAdmin, DgTasks, BtnBrowseScript, BtnRegister, BtnRefresh,
                BtnViewLog, BtnRunNow, BtnDelete
            };

            // 日付デフォルト値
            DpStartDate.SelectedDate = DateTime.Today;
            TxtStartTime.Text = DateTime.Now.AddMinutes(5).ToString("HH:mm");
            
            // 初期ロード
            _ = RefreshTaskListAsync();
        }

        private void SetUiEnabled(bool enabled)
        {
            if (_managedControls == null) return;
            foreach (var control in _managedControls)
            {
                if (control != null)
                {
                    control.IsEnabled = enabled;
                }
            }
        }

        private async Task RefreshTaskListAsync()
        {
            SetUiEnabled(false);
            try
            {
                var tasks = await Task.Run(() => _manager.GetTasks());
                DgTasks.ItemsSource = tasks;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"タスク一覧の取得に失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetUiEnabled(true);
            }
        }

        private async void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            await RefreshTaskListAsync();
        }

        private void BtnBrowseScript_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "PowerShell Scripts (*.ps1)|*.ps1|All Files (*.*)|*.*",
                Title = "PowerShell スクリプトの選択"
            };

            if (dialog.ShowDialog() == true)
            {
                TxtScriptPath.Text = dialog.FileName;
                
                // タスク名が空ならファイル名から自動入力
                if (string.IsNullOrWhiteSpace(TxtTaskName.Text))
                {
                    TxtTaskName.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
                }
            }
        }

        private void RbUser_Checked(object sender, RoutedEventArgs e)
        {
            if (SpSpecificUserFields == null) return;

            if (RbSpecificUser.IsChecked == true)
            {
                SpSpecificUserFields.Visibility = Visibility.Visible;
            }
            else
            {
                SpSpecificUserFields.Visibility = Visibility.Collapsed;
            }
        }

        private void CbTriggerType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SpStartDateTime == null || SpWeeklyDays == null || SpRepetition == null) return;

            var selectedItem = CbTriggerType.SelectedItem as ComboBoxItem;
            var tagStr = selectedItem?.Tag?.ToString() ?? "Immediate";
            if (!Enum.TryParse(tagStr, out TriggerType triggerType))
            {
                triggerType = TriggerType.Immediate;
            }

            // デフォルトは非表示
            SpStartDateTime.Visibility = Visibility.Collapsed;
            SpWeeklyDays.Visibility = Visibility.Collapsed;
            SpRepetition.Visibility = Visibility.Collapsed;

            switch (triggerType)
            {
                case TriggerType.Immediate:
                case TriggerType.Logon:
                    break;

                case TriggerType.Daily:
                    SpStartDateTime.Visibility = Visibility.Visible;
                    SpRepetition.Visibility = Visibility.Visible;
                    break;

                case TriggerType.Weekly:
                    SpStartDateTime.Visibility = Visibility.Visible;
                    SpWeeklyDays.Visibility = Visibility.Visible;
                    SpRepetition.Visibility = Visibility.Visible;
                    break;

                case TriggerType.Repetition:
                    SpStartDateTime.Visibility = Visibility.Visible;
                    SpRepetition.Visibility = Visibility.Visible;
                    break;
            }
        }

        private async void BtnRegister_Click(object sender, RoutedEventArgs e)
        {
            var taskName = TxtTaskName.Text.Trim();
            var scriptPath = TxtScriptPath.Text.Trim();

            if (string.IsNullOrWhiteSpace(taskName))
            {
                MessageBox.Show("タスク名を入力してください。", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
            {
                MessageBox.Show("有効なスクリプトファイルを選択してください。", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 特定ユーザー指定時の認証情報チェック
            string? specificUser = null;
            string? specificPassword = null;
            if (RbSpecificUser.IsChecked == true)
            {
                specificUser = TxtSpecificUser.Text.Trim();
                specificPassword = PbSpecificPassword.Password;

                if (string.IsNullOrWhiteSpace(specificUser) || string.IsNullOrWhiteSpace(specificPassword))
                {
                    MessageBox.Show("特定のユーザーで実行する場合は、ユーザー名とパスワードを入力してください。", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            var selectedItem = CbTriggerType.SelectedItem as ComboBoxItem;
            var tagStr = selectedItem?.Tag?.ToString() ?? "Immediate";
            if (!Enum.TryParse(tagStr, out TriggerType triggerType))
            {
                triggerType = TriggerType.Immediate;
            }
            
            // 開始日時の構成
            DateTime? startDateTime = null;
            if (SpStartDateTime.Visibility == Visibility.Visible)
            {
                var date = DpStartDate.SelectedDate ?? DateTime.Today;
                var timeStr = TxtStartTime.Text.Trim();
                if (!TimeSpan.TryParse(timeStr, out TimeSpan time))
                {
                    MessageBox.Show("開始時刻の形式が正しくありません (例: 14:30)。", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                startDateTime = date.Add(time);
            }

            // 曜日の構成
            var weeklyDays = new List<DaysOfTheWeek>();
            if (SpWeeklyDays.Visibility == Visibility.Visible)
            {
                if (ChkMon.IsChecked == true) weeklyDays.Add(DaysOfTheWeek.Monday);
                if (ChkTue.IsChecked == true) weeklyDays.Add(DaysOfTheWeek.Tuesday);
                if (ChkWed.IsChecked == true) weeklyDays.Add(DaysOfTheWeek.Wednesday);
                if (ChkThu.IsChecked == true) weeklyDays.Add(DaysOfTheWeek.Thursday);
                if (ChkFri.IsChecked == true) weeklyDays.Add(DaysOfTheWeek.Friday);
                if (ChkSat.IsChecked == true) weeklyDays.Add(DaysOfTheWeek.Saturday);
                if (ChkSun.IsChecked == true) weeklyDays.Add(DaysOfTheWeek.Sunday);
            }

            // 繰り返し間隔の構成
            double? repeatInterval = null;
            if (SpRepetition.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(TxtRepetitionInterval.Text))
            {
                if (!double.TryParse(TxtRepetitionInterval.Text.Trim(), out double minutes) || minutes <= 0)
                {
                    MessageBox.Show("繰り返し間隔は正の数値を入力してください。", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                repeatInterval = minutes;
            }

            var runAsCurrentUser = RbCurrentUser.IsChecked == true;
            var runWithHighest = ChkRunAsAdmin.IsChecked == true;

            SetUiEnabled(false);
            try
            {
                await Task.Run(() => _manager.RegisterTask(
                    taskName,
                    scriptPath,
                    triggerType,
                    startDateTime,
                    weeklyDays,
                    repeatInterval,
                    runAsCurrentUser,
                    specificUser,
                    specificPassword,
                    runWithHighest
                ));

                // メモリ上のプレーンテキストパスワードを早急にクリア
                specificPassword = null;

                MessageBox.Show($"タスク '{taskName}' を正常に登録しました。", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
                await RefreshTaskListAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"タスクの登録に失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetUiEnabled(true);
            }
        }

        private async void BtnRunNow_Click(object sender, RoutedEventArgs e)
        {
            if (DgTasks.SelectedItem is TaskModel selected)
            {
                SetUiEnabled(false);
                try
                {
                    await Task.Run(() => _manager.RunTask(selected.TaskName));
                    MessageBox.Show($"タスク '{selected.TaskName}' を手動起動しました。結果は数秒後に反映されます。", "情報", MessageBoxButton.OK, MessageBoxImage.Information);
                    await RefreshTaskListAsync();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"タスクの実行に失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    SetUiEnabled(true);
                }
            }
            else
            {
                MessageBox.Show("実行するタスクを一覧から選択してください。", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            if (DgTasks.SelectedItem is TaskModel selected)
            {
                var result = MessageBox.Show($"タスク '{selected.TaskName}' を削除してもよろしいですか？", "確認", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    SetUiEnabled(false);
                    try
                    {
                        await Task.Run(() => _manager.DeleteTask(selected.TaskName));
                        MessageBox.Show($"タスク '{selected.TaskName}' を削除しました。", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
                        await RefreshTaskListAsync();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"タスクの削除に失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    finally
                    {
                        SetUiEnabled(true);
                    }
                }
            }
            else
            {
                MessageBox.Show("削除するタスクを一覧から選択してください。", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnViewLog_Click(object sender, RoutedEventArgs e)
        {
            if (DgTasks.SelectedItem is TaskModel selected)
            {
                if (string.IsNullOrEmpty(selected.LogPath) || !File.Exists(selected.LogPath))
                {
                    MessageBox.Show("このタスクのログファイルがまだ生成されていません。タスクが一度も実行されていない可能性があります。", "情報", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "notepad.exe",
                        Arguments = $"\"{selected.LogPath}\"",
                        UseShellExecute = true
                    };
                    Process.Start(psi);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"ログファイルの表示に失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                MessageBox.Show("ログを表示するタスクを一覧から選択してください。", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void PbSpecificPassword_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (PbSpecificPassword == null || PbWatermark == null) return;
            PbWatermark.Visibility = string.IsNullOrEmpty(PbSpecificPassword.Password) ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}