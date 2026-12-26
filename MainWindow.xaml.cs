using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;

namespace InsightwareLoader
{
    public enum ToastKind { Ok, Info, Warn, Err }

    public partial class MainWindow : Window
    {
        private bool _busy;
        private bool _closing;
        private bool _armDelete;
        private string? _gameRoot;
        private Installer.ManifestData? _manifest;
        private Installer.BepState? _bep;
        private string? _activatedKey;
        private LicenseCheck? _license;
        private DispatcherTimer? _armTimer;

        public MainWindow()
        {
            InitializeComponent();
            Theme.Apply();
            Loaded += OnLoaded;
            Closing += (_, __) => _closing = true;
            AllowDrop = true;
            Drop += OnDrop;
            AuthKeyBox.KeyDown += AuthKeyBox_KeyDown;
        }

        // ============================================================
        // STARTUP + VIEW SWITCHING
        // ============================================================

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            StartBackground();
            StartEntrance();

            DetectGame(notify: false);

            // License gate: restore the activated key (vault, then handoff).
            _activatedKey = KeyVault.Load();
            if (_activatedKey == null && _gameRoot != null)
            {
                string handoff = LicenseClient.ReadHandoff(_gameRoot);
                if (handoff != "")
                {
                    _activatedKey = handoff;
                    try
                    {
                        KeyVault.Store(handoff);
                        AppendLog("Ключ принят из папки игры и сохранён в хранилище.");
                    }
                    catch (Exception ex)
                    {
                        AppendLog("Ключ принят из папки игры, хранилище недоступно: " + ex.Message);
                    }
                }
            }

            if (_activatedKey == null)
            {
                ShowView(AuthView);
                return;
            }

            // The loader has a key: verify it against the signed registry once.
            SetBusy(true);
            StatusChipText.Text = "Проверка лицензии…";
            try
            {
                LicenseCheck check = await LicenseClient.CheckKeyAsync(_activatedKey, AppendLog);
                _license = check;

                if (check.Error != "")
                {
                    // Registry unreachable: don't lock the user out, installation
                    // needs network anyway and will fail loudly there.
                    ShowView(MainView);
                    RefreshUi();
                    AppendLog("Реестр недоступен, проверка отложена: " + check.Error);
                }
                else if (!check.Exists || check.Revoked)
                {
                    // Stale or revoked key: drop everything and re-lock.
                    _activatedKey = null;
                    KeyVault.Clear();
                    if (_gameRoot != null)
                        LicenseClient.DeleteHandoff(_gameRoot);
                    ShowView(AuthView);
                    AuthStatus.Text = check.Revoked
                        ? "Ключ отозван. Введи другой ключ."
                        : "Ключ больше не действует в реестре. Введи ключ.";
                    AuthStatus.Foreground = new SolidColorBrush(Theme.Err);
                    ShowToast(check.Revoked ? "Ключ отозван" : "Ключ не найден в реестре", ToastKind.Err);
                }
                else
                {
                    ShowView(MainView);
                    WriteHandoffIfNeeded();
                    RefreshUi();
                    ShowToast("Лицензия активна: " + check.KindLabel, ToastKind.Ok);
                }
            }
            catch (Exception ex)
            {
                ShowView(MainView);
                AppendLog("Ошибка проверки лицензии: " + ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void ShowView(UIElement view)
        {
            AuthView.Visibility = Visibility.Collapsed;
            MainView.Visibility = Visibility.Collapsed;
            BepView.Visibility = Visibility.Collapsed;
            view.Visibility = Visibility.Visible;
        }

        // ============================================================
        // BACKGROUND ANIMATION + ENTRANCE
        // ============================================================

        private void StartBackground()
        {
            DriveOrb(Orb1T, 15, 60, 19.0);
            DriveOrb(Orb2T, -70, 40, 23.0);
            DriveOrb(Orb3T, 45, -55, 27.0);
        }

        private void DriveOrb(TranslateTransform t, double dx, double dy, double seconds)
        {
            var sb = new Storyboard();

            var ax = new DoubleAnimation
            {
                From = 0,
                To = dx,
                Duration = TimeSpan.FromSeconds(seconds),
                AutoReverse = true,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(ax, t);
            Storyboard.SetTargetProperty(ax, new PropertyPath("X"));
            sb.Children.Add(ax);

            var ay = new DoubleAnimation
            {
                From = 0,
                To = dy,
                Duration = TimeSpan.FromSeconds(seconds * 1.37),
                AutoReverse = true,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(ay, t);
            Storyboard.SetTargetProperty(ay, new PropertyPath("Y"));
            sb.Children.Add(ay);

            sb.Begin(this, true);
        }

        private void StartEntrance()
        {
            RootBorder.Opacity = 0;
            var tf = new TranslateTransform(0, 14);
            RootBorder.RenderTransform = tf;

            var fade = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.35))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var rise = new DoubleAnimation(14, 0, TimeSpan.FromSeconds(0.4))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            fade.BeginTime = TimeSpan.Zero;
            rise.BeginTime = TimeSpan.Zero;

            var sb = new Storyboard();
            Storyboard.SetTarget(fade, RootBorder);
            Storyboard.SetTargetProperty(fade, new PropertyPath("Opacity"));
            Storyboard.SetTarget(rise, tf);
            Storyboard.SetTargetProperty(rise, new PropertyPath("Y"));
            sb.Children.Add(fade);
            sb.Children.Add(rise);
            sb.Begin(this);
        }

        // ============================================================
        // LICENSE GATE (auth view)
        // ============================================================

        private async void AuthActivateBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;

            string key = LicenseClient.NormalizeKey(AuthKeyBox.Password);
            if (!LicenseClient.IsValidFormat(key))
            {
                AuthStatus.Text = "Неверный формат ключа.";
                AuthStatus.Foreground = new SolidColorBrush(Theme.Warn);
                return;
            }

            SetBusy(true);
            AuthStatus.Text = "Проверяем ключ по подписанному реестру…";
            AuthStatus.Foreground = new SolidColorBrush(Theme.Muted);
            try
            {
                LicenseCheck check = await LicenseClient.CheckKeyAsync(key, AppendLog);

                if (check.Error != "")
                {
                    AuthStatus.Text = "Реестр недоступен: " + check.Error;
                    AuthStatus.Foreground = new SolidColorBrush(Theme.Err);
                }
                else if (check.Revoked)
                {
                    AuthStatus.Text = "Этот ключ отозван. Используй другой.";
                    AuthStatus.Foreground = new SolidColorBrush(Theme.Err);
                    ShowToast("Ключ отозван", ToastKind.Err);
                }
                else if (!check.Exists)
                {
                    AuthStatus.Text = "Такого ключа нет в подписанном реестре. Проверь ввод.";
                    AuthStatus.Foreground = new SolidColorBrush(Theme.Warn);
                    ShowToast("Ключ не найден", ToastKind.Warn);
                }
                else
                {
                    _activatedKey = key;
                    _license = check;
                    KeyVault.Store(key);
                    AuthKeyBox.Clear();
                    AppendLog("Ключ валиден (" + check.KindLabel + "), сохранён в хранилище лоадера.");
                    ShowView(MainView);
                    WriteHandoffIfNeeded();
                    RefreshUi();
                    ShowToast("Лицензия активна: " + check.KindLabel, ToastKind.Ok);
                }
            }
            catch (Exception ex)
            {
                AuthStatus.Text = "Ошибка проверки: " + ex.Message;
                AuthStatus.Foreground = new SolidColorBrush(Theme.Err);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void AuthKeyBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                AuthActivateBtn_Click(sender, e);
        }

        private void ResetLicenseBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;

            _activatedKey = null;
            _license = null;
            KeyVault.Clear();
            bool removed = _gameRoot != null && LicenseClient.DeleteHandoff(_gameRoot);
            AppendLog("Ключ лоадера сброшен" + (removed ? " (handoff удалён)" : "") +
                      ". Лицензия внутри игры сбрасывается её окном ключа (F9).");
            AuthStatus.Text = "Введи ключ лицензии Insightware";
            AuthStatus.Foreground = new SolidColorBrush(Theme.Muted);
            ShowView(AuthView);
            ShowToast("Ключ сброшен", ToastKind.Info);
        }

        // ============================================================
        // MAIN VIEW: GAME CARD, INSTALL / UNINSTALL
        // ============================================================

        private void DetectGame(string? forced = null, bool notify = true)
        {
            string path = forced ?? SettingsStore.Load().GamePath;
            if (string.IsNullOrWhiteSpace(path))
                path = GameLocator.FindViaSteam();

            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            {
                _gameRoot = path;
                SettingsStore.Save(new SettingsStore.Data { GamePath = path });
            }
            else
            {
                _gameRoot = null;
            }

            _manifest = _gameRoot != null ? Installer.ReadManifest(_gameRoot) : null;
            _bep = _gameRoot != null ? Installer.DetectBepInEx(_gameRoot) : null;
        }

        private void RefreshUi()
        {
            SourceFooter.Text = Installer.SourceLabel;
            SourceChipText.Text = "GitHub";

            if (_gameRoot == null)
            {
                StateTitle.Text = "R.E.P.O.";
                StateSub.Text = "Папка игры не выбрана — укажи её вручную или перетащи сюда";
                StatusChipText.Text = "Не установлен";
                StatusChipText.Foreground = new SolidColorBrush(Theme.Muted);
                InstallBtn.Content = "Установить";
                _armDelete = false;
                return;
            }

            StateTitle.Text = "R.E.P.O.";
            StateSub.Text = _gameRoot +
                (_bep != null && _bep.Found
                    ? "   ·   найден BepInEx" + (_bep.Mods > 0 ? " (" + _bep.Mods + " модов)" : "")
                    : "");

            if (_manifest != null)
            {
                StatusChipText.Text = "Установлен · сборка " + _manifest.Version +
                                      " · " + _manifest.Files.Count + " файлов";
                StatusChipText.Foreground = new SolidColorBrush(Theme.Accent);
                InstallBtn.Content = _armDelete ? "Точно удалить?" : "Удалить";
            }
            else
            {
                StatusChipText.Text = "Не установлен";
                StatusChipText.Foreground = new SolidColorBrush(Theme.Muted);
                InstallBtn.Content = "Установить";
            }
        }

        private async void InstallBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;

            if (_gameRoot == null)
            {
                PickGameFolder();
                if (_gameRoot == null)
                {
                    ShowToast("Сначала выбери папку игры", ToastKind.Warn);
                    return;
                }
            }

            if (_manifest != null)
            {
                // Installed: the button deletes (two-step confirm).
                if (!_armDelete)
                {
                    _armDelete = true;
                    RefreshUi();
                    StartArmTimer();
                    ShowToast("Нажми ещё раз для удаления", ToastKind.Warn);
                    return;
                }

                StopArmTimer();
                _armDelete = false;
                await UninstallFlowAsync();
                return;
            }

            // Not installed: fresh install, with a BepInEx cleanup stop.
            Installer.BepState bep = Installer.DetectBepInEx(_gameRoot);
            if (bep.Found)
            {
                _bep = bep;
                BepText.Text = "В папке игры найден BepInEx" +
                               (bep.Mods > 0 ? " (" + bep.Mods + " модов в plugins)" : "") +
                               ": " + bep.Dir;
                ShowView(BepView);
                return;
            }

            await InstallFlowAsync();
        }

        private async void BepConfirmBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _gameRoot == null || _bep == null)
                return;

            SetBusy(true);
            try
            {
                int removed = await Installer.RemoveBepInExAsync(_gameRoot, new Progress<string>(AppendLog));
                _bep = Installer.DetectBepInEx(_gameRoot);
                AppendLog("Очистка завершена, удалено элементов: " + removed);
                ShowToast("Модификации удалены (" + removed + ")", ToastKind.Ok);
            }
            catch (Exception ex)
            {
                AppendLog("ОШИБКА очистки: " + ex.Message);
                ShowToast("Ошибка очистки: " + ex.Message, ToastKind.Err);
            }
            finally
            {
                SetBusy(false);
                // Back to the main menu; installation stays a manual click.
                ShowView(MainView);
                RefreshUi();
            }
        }

        private async void BepSkipBtn_Click(object sender, RoutedEventArgs e)
        {
            ShowView(MainView);
            AppendLog("Установка поверх существующего BepInEx.");
            await InstallFlowAsync();
        }

        private async Task InstallFlowAsync()
        {
            if (_busy || _gameRoot == null)
                return;

            SetBusy(true);
            ProgressPanel.Visibility = Visibility.Visible;
            MainProgress.Value = 0;
            ProgressPct.Text = "0%";
            ProgressFile.Text = "";
            try
            {
                var log = new Progress<string>(AppendLog);
                var prog = new Progress<(string file, double pct)>(p =>
                {
                    MainProgress.Value = p.pct;
                    ProgressPct.Text = ((int)p.pct) + "%";
                    ProgressFile.Text = p.file;
                });

                InstallReport rep = await Installer.InstallFromRepoAsync(_gameRoot, log, prog);
                _manifest = Installer.ReadManifest(_gameRoot);
                _bep = Installer.DetectBepInEx(_gameRoot);
                AppendLog("Готово: " + rep.Files + " файлов, " + (rep.Bytes / 1048576.0).ToString("0.##") + " MB.");
                ShowToast("Установлено: " + rep.Files + " файлов", ToastKind.Ok);
                WriteHandoffIfNeeded();
            }
            catch (Exception ex)
            {
                AppendLog("ОШИБКА установки: " + ex.Message);
                ShowToast("Ошибка установки", ToastKind.Err);
            }
            finally
            {
                SetBusy(false);
                RefreshUi();
            }
        }

        private async Task UninstallFlowAsync()
        {
            if (_busy || _gameRoot == null)
                return;

            SetBusy(true);
            try
            {
                int deleted = await Installer.UninstallAsync(_gameRoot, new Progress<string>(AppendLog));
                _manifest = Installer.ReadManifest(_gameRoot);
                AppendLog("Удалено файлов: " + deleted + ". Лицензия не тронута.");
                ShowToast("Мод удалён (" + deleted + " файлов)", ToastKind.Ok);
            }
            catch (Exception ex)
            {
                AppendLog("ОШИБКА удаления: " + ex.Message);
                ShowToast("Ошибка удаления", ToastKind.Err);
            }
            finally
            {
                SetBusy(false);
                RefreshUi();
            }
        }

        private void StartArmTimer()
        {
            StopArmTimer();
            _armTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _armTimer.Tick += (s, _) =>
            {
                _armDelete = false;
                RefreshUi();
                StopArmTimer();
            };
            _armTimer.Start();
        }

        private void StopArmTimer()
        {
            _armTimer?.Stop();
            _armTimer = null;
        }

        // ============================================================
        // GAME FOLDER
        // ============================================================

        private void FolderBtn_Click(object sender, RoutedEventArgs e)
        {
            PickGameFolder();
        }

        private void PickGameFolder()
        {
            var dlg = new OpenFolderDialog
            {
                Title = "Выбери папку игры R.E.P.O."
            };
            if (_gameRoot != null && Directory.Exists(_gameRoot))
                dlg.InitialDirectory = _gameRoot;

            if (dlg.ShowDialog(this) != true)
                return;

            string path = dlg.FolderName;
            bool looks = GameLocator.LooksLikeGame(path);
            SetGameRoot(path, notify: true);
            AppendLog("Папка игры: " + path + (looks ? "" : "  (похоже, это не игра — но можно установить)"));
            if (!looks)
                ShowToast("Папка не похожа на игру, но подойдёт", ToastKind.Warn);
        }

        private void SetGameRoot(string path, bool notify)
        {
            DetectGame(forced: path, notify: notify);
            RefreshUi();
            WriteHandoffIfNeeded();
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[]? files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && Directory.Exists(files[0]))
                    SetGameRoot(files[0], notify: true);
            }
        }

        // ============================================================
        // HANDOFF (loader -> game key transfer)
        // ============================================================

        private void WriteHandoffIfNeeded()
        {
            if (_gameRoot == null || _activatedKey == null)
                return;

            string existing = LicenseClient.ReadHandoff(_gameRoot);
            if (existing == _activatedKey)
                return;

            try
            {
                LicenseClient.WriteHandoff(_gameRoot, _activatedKey);
                AppendLog("Ключ передан игре: " + LicenseClient.HandoffPath(_gameRoot));
            }
            catch (Exception ex)
            {
                AppendLog("Не удалось записать ключ в игру: " + ex.Message);
            }
        }

        // ============================================================
        // UI PLUMBING
        // ============================================================

        private void SetBusy(bool busy)
        {
            _busy = busy;
            InstallBtn.IsEnabled = !busy;
            FolderBtn.IsEnabled = !busy;
            ResetLicenseBtn.IsEnabled = !busy;
            AuthActivateBtn.IsEnabled = !busy;
            BepConfirmBtn.IsEnabled = !busy;
            BepSkipBtn.IsEnabled = !busy;
        }

        private void LogToggle_Click(object sender, RoutedEventArgs e)
        {
            if (LogBox.Visibility == Visibility.Visible)
            {
                LogBox.Visibility = Visibility.Collapsed;
                LogToggle.Content = "Показать ▾";
            }
            else
            {
                LogBox.Visibility = Visibility.Visible;
                LogToggle.Content = "Скрыть ▴";
            }
        }

        private void AppendLog(string line)
        {
            LogBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line + Environment.NewLine);
            LogBox.CaretIndex = LogBox.Text.Length;
        }

        // Minimal rectangular toasts: one at a time, colored left edge,
        // fade + rise in, fade out. Never overflows the window.
        private void ShowToast(string text, ToastKind kind)
        {
            ToastHost.Children.Clear();

            Color edge = kind switch
            {
                ToastKind.Ok => Theme.Accent,
                ToastKind.Warn => Theme.Warn,
                ToastKind.Err => Theme.Err,
                _ => Theme.Muted
            };

            var slip = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x14, 0x14, 0x18)),
                BorderThickness = new Thickness(3, 1, 1, 1),
                BorderBrush = new SolidColorBrush(edge),
                Padding = new Thickness(10, 6, 12, 6),
                MaxWidth = 360,
                HorizontalAlignment = HorizontalAlignment.Right,
                Opacity = 0
            };
            slip.Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Theme.Text)
            };
            ToastHost.Children.Add(slip);

            var tf = new TranslateTransform(0, 10);
            slip.RenderTransform = tf;

            var sb = new Storyboard();
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180));
            var rise = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(260))
            {
                BeginTime = TimeSpan.FromSeconds(2.6)
            };
            Storyboard.SetTarget(fadeIn, slip);
            Storyboard.SetTargetProperty(fadeIn, new PropertyPath("Opacity"));
            Storyboard.SetTarget(rise, tf);
            Storyboard.SetTargetProperty(rise, new PropertyPath("Y"));
            Storyboard.SetTarget(fadeOut, slip);
            Storyboard.SetTargetProperty(fadeOut, new PropertyPath("Opacity"));
            sb.Children.Add(fadeIn);
            sb.Children.Add(rise);
            sb.Children.Add(fadeOut);

            fadeOut.Completed += (s, _) =>
            {
                if (!_closing)
                    ToastHost.Children.Remove(slip);
            };
            sb.Begin(this);
        }

        private void MinBtn_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
