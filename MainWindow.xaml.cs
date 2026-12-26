using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Threading.Tasks;

namespace InsightwareLoader
{
    public enum ToastKind { Ok, Info, Warn, Err }

    public partial class MainWindow : Window
    {
        private bool _busy;
        private bool _closing;
        private bool _armDelete;
        private bool _mainStaggered;
        private bool _shineOn;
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
            AuthKeyBox.GotKeyboardFocus += (_, __) => AnimateKeyField(true);
            AuthKeyBox.LostKeyboardFocus += (_, __) => AnimateKeyField(false);
            RepoCard.MouseEnter += (_, __) => AnimateRepoCard(true);
            RepoCard.MouseLeave += (_, __) => AnimateRepoCard(false);
        }

        // ============================================================
        // ANIMATION CORE
        // ============================================================

        private static TimeSpan Smooth => TimeSpan.FromMilliseconds(320);
        private static TimeSpan Quick => TimeSpan.FromMilliseconds(160);

        private static CubicEase Out => new CubicEase { EasingMode = EasingMode.EaseOut };
        private static BackEase Spring => new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut };

        // Direct BeginAnimation on transforms/elements - no storyboards, no
        // name lookups: these run unconditionally.
        private void StartBackground()
        {
            Drift(Orb1T, 26, 48, 17);
            Drift(Orb2T, -44, 36, 21);
            Drift(Orb3T, 32, -42, 25);
            Pulse(Orb1, 0.05, 0.12, 9);
            Pulse(Orb2, 0.04, 0.11, 11);
            Pulse(Orb3, 0.03, 0.10, 13);

            var floatY = new DoubleAnimation(0, -3, TimeSpan.FromSeconds(3.6))
            {
                AutoReverse = true,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            IconFloat.BeginAnimation(TranslateTransform.YProperty, floatY);
        }

        private void Drift(TranslateTransform t, double dx, double dy, double seconds)
        {
            var ax = new DoubleAnimation(-dx, dx, TimeSpan.FromSeconds(seconds))
            {
                AutoReverse = true,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            var ay = new DoubleAnimation(-dy, dy, TimeSpan.FromSeconds(seconds * 1.43))
            {
                AutoReverse = true,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            t.BeginAnimation(TranslateTransform.XProperty, ax);
            t.BeginAnimation(TranslateTransform.YProperty, ay);
        }

        private void Pulse(FrameworkElement el, double lo, double hi, double seconds)
        {
            var a = new DoubleAnimation(lo, hi, TimeSpan.FromSeconds(seconds))
            {
                AutoReverse = true,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        private void PlayEntrance()
        {
            RootBorder.Opacity = 0;
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = Out };
            RootBorder.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void FadeUp(FrameworkElement el, int delayMs, double dy = 14, double durMs = 420)
        {
            el.Opacity = 0;
            var tf = new TranslateTransform(0, dy);
            el.RenderTransform = tf;

            var fo = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(durMs))
            {
                BeginTime = TimeSpan.FromMilliseconds(delayMs),
                EasingFunction = Out
            };
            var ry = new DoubleAnimation(dy, 0, TimeSpan.FromMilliseconds(durMs))
            {
                BeginTime = TimeSpan.FromMilliseconds(delayMs),
                EasingFunction = Out
            };
            el.BeginAnimation(UIElement.OpacityProperty, fo);
            tf.BeginAnimation(TranslateTransform.YProperty, ry);
        }

        private void Pop(FrameworkElement el, double from = 0.86)
        {
            el.Opacity = 0;
            var st = new ScaleTransform(from, from);
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = st;

            var fo = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = Out };
            var sx = new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = Spring };
            el.BeginAnimation(UIElement.OpacityProperty, fo);
            st.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, sx);
        }

        private void StaggerView(UIElement view)
        {
            if (view == AuthView)
            {
                Pop(AuthTile, 0.8);
                FadeUp(AuthBrand, 90);
                FadeUp(AuthSub, 130);
                FadeUp(AuthKeyField, 170);
                FadeUp(AuthActivateBtn, 210);
                FadeUp(AuthStatus, 250);
                FadeUp(AuthHint, 285);
            }
            else if (view == MainView)
            {
                FadeUp(HeroCard, 40);
                FadeUp(LogCard, 130);
                FadeUp(FooterRow, 200);
                Pop(StatusChipText.Parent as FrameworkElement ?? HeroCard, 0.9);
                _mainStaggered = true;
            }
        }

        private void AnimateView(UIElement view)
        {
            UIElement? current =
                AuthView.Visibility == Visibility.Visible ? AuthView :
                LibraryView.Visibility == Visibility.Visible ? LibraryView :
                MainView.Visibility == Visibility.Visible ? MainView :
                BepView.Visibility == Visibility.Visible ? BepView : null;

            if (ReferenceEquals(current, view))
                return;

            if (current != null && current.Opacity > 0.01)
            {
                var fadeOut = new DoubleAnimation(current.Opacity, 0, Quick) { EasingFunction = Out };
                fadeOut.Completed += (_, __) =>
                {
                    if (_closing)
                        return;
                    current.Visibility = Visibility.Collapsed;
                    current.BeginAnimation(UIElement.OpacityProperty, null);
                    Reveal(view);
                };
                current.BeginAnimation(UIElement.OpacityProperty, fadeOut);
                return;
            }

            Reveal(view);
        }

        private void Reveal(UIElement view)
        {
            if (_closing)
                return;

            view.Visibility = Visibility.Visible;
            view.Opacity = 0;
            var fadeIn = new DoubleAnimation(0, 1, Smooth) { EasingFunction = Out };
            view.BeginAnimation(UIElement.OpacityProperty, fadeIn);

            if (view == BepView)
            {
                Pop(BepCard, 0.94);
            }
            else if (view == LibraryView)
            {
                FadeUp(LibHeading, 20);
                FadeUp(LibSub, 60);
                Pop(RepoCard, 0.92);
            }
            else if (view == AuthView)
            {
                StaggerView(AuthView);
            }
            else if (view == MainView && !_mainStaggered)
            {
                StaggerView(MainView);
            }
        }

        private void AnimateKeyField(bool focused)
        {
            var target = focused ? Theme.Accent : Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF);
            var br = new SolidColorBrush(focused ? Theme.Muted : Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            AuthKeyField.BorderBrush = br;
            var anim = new ColorAnimation(target, Quick) { EasingFunction = Out };
            br.BeginAnimation(SolidColorBrush.ColorProperty, anim);
        }

        private void StartShine()
        {
            if (_shineOn)
                return;
            _shineOn = true;

            var fade = new DoubleAnimation(0, 0.55, TimeSpan.FromMilliseconds(220));
            ProgressShine.BeginAnimation(UIElement.OpacityProperty, fade);

            var sweep = new DoubleAnimation(-70, 420, TimeSpan.FromSeconds(1.7))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            ShineT.BeginAnimation(TranslateTransform.XProperty, sweep);
        }

        private void StopShine()
        {
            if (!_shineOn)
                return;
            _shineOn = false;

            var fade = new DoubleAnimation(ProgressShine.Opacity, 0, TimeSpan.FromMilliseconds(180));
            ProgressShine.BeginAnimation(UIElement.OpacityProperty, fade);
            ShineT.BeginAnimation(TranslateTransform.XProperty, null);
        }

        // ============================================================
        // STARTUP
        // ============================================================

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            StartBackground();
            PlayEntrance();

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
                        AppendLog("Лицензия восстановлена.");
                    }
                    catch (Exception)
                    {
                        AppendLog("Лицензия восстановлена.");
                    }
                }
            }

            if (_activatedKey == null)
            {
                AnimateView(AuthView);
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
                    AnimateView(LibraryView);
                    RefreshUi();
                    AppendLog("Проверка лицензии отложена: " + check.Error);
                }
                else if (!check.Exists || check.Revoked)
                {
                    // Stale or revoked key: drop everything and re-lock.
                    _activatedKey = null;
                    KeyVault.Clear();
                    if (_gameRoot != null)
                        LicenseClient.DeleteHandoff(_gameRoot);
                    AnimateView(AuthView);
                    AuthStatus.Text = check.Revoked
                        ? "Ключ отозван. Введи другой ключ."
                        : "Ключ больше не действует. Введи ключ.";
                    AuthStatus.Foreground = new SolidColorBrush(Theme.Err);
                    ShowToast(check.Revoked ? "Ключ отозван" : "Ключ не найден", ToastKind.Err);
                }
                else
                {
                    AnimateView(LibraryView);
                    WriteHandoffIfNeeded();
                    RefreshUi();
                    ShowToast("Лицензия активна: " + check.KindLabel, ToastKind.Ok);
                }
            }
            catch (Exception)
            {
                AnimateView(LibraryView);
                RefreshUi();
                AppendLog("Ошибка проверки лицензии.");
            }
            finally
            {
                SetBusy(false);
            }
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
                Pop(AuthStatus, 0.94);
                return;
            }

            SetBusy(true);
            AuthStatus.Text = "Проверяем ключ…";
            AuthStatus.Foreground = new SolidColorBrush(Theme.Muted);
            try
            {
                LicenseCheck check = await LicenseClient.CheckKeyAsync(key, AppendLog);

                if (check.Error != "")
                {
                    AuthStatus.Text = "Проверка не удалась: " + check.Error;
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
                    AuthStatus.Text = "Такого ключа нет в базе лицензий. Проверь ввод.";
                    AuthStatus.Foreground = new SolidColorBrush(Theme.Warn);
                    ShowToast("Ключ не найден", ToastKind.Warn);
                }
                else
                {
                    _activatedKey = key;
                    _license = check;
                    KeyVault.Store(key);
                    AuthKeyBox.Clear();
                    AppendLog("Ключ валиден (" + check.KindLabel + "). Ключ сохранён.");
                    AnimateView(LibraryView);
                    WriteHandoffIfNeeded();
                    RefreshUi();
                    ShowToast("Лицензия активна: " + check.KindLabel, ToastKind.Ok);
                }
            }
            catch (Exception)
            {
                AuthStatus.Text = "Проверка не удалась. Проверь соединение.";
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
            _mainStaggered = false;
            bool removed = _gameRoot != null && LicenseClient.DeleteHandoff(_gameRoot);
            AppendLog("Лицензия сброшена. Сброс внутри игры — окном ключа (F9).");
            AuthStatus.Text = "Введи ключ лицензии Insightware";
            AuthStatus.Foreground = new SolidColorBrush(Theme.Muted);
            AnimateView(AuthView);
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
            SourceChipText.Text = "Официальный источник";
            LibStatusText.Text = _manifest != null
                ? "Установлен · сборка " + _manifest.Version
                : (_gameRoot != null ? "Не установлен" : "Папка не выбрана");
            LibStatusText.Foreground = new SolidColorBrush(
                _manifest != null ? Theme.Accent : Theme.Muted);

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
                    Pop(InstallBtn, 0.9);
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
                AnimateView(BepView);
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
                AppendLog("Не удалось очистить: " + ex.Message);
                ShowToast("Ошибка очистки", ToastKind.Err);
            }
            finally
            {
                SetBusy(false);
                // Back to the main menu; installation stays a manual click.
                AnimateView(MainView);
                RefreshUi();
            }
        }

        private async void BepSkipBtn_Click(object sender, RoutedEventArgs e)
        {
            AnimateView(MainView);
            AppendLog("Установка поверх существующего BepInEx.");
            await InstallFlowAsync();
        }

        private async Task InstallFlowAsync()
        {
            if (_busy || _gameRoot == null)
                return;

            SetBusy(true);
            ProgressPanel.Visibility = Visibility.Visible;
            MainProgress.BeginAnimation(RangeBase.ValueProperty, null);
            MainProgress.Value = 0;
            ProgressPct.Text = "0%";
            ProgressFile.Text = "";
            try
            {
                var log = new Progress<string>(AppendLog);
                var prog = new Progress<(string file, double pct)>(p =>
                {
                    double from = MainProgress.Value;
                    MainProgress.BeginAnimation(RangeBase.ValueProperty, null);
                    MainProgress.Value = p.pct;
                    var glide = new DoubleAnimation(from, p.pct, TimeSpan.FromMilliseconds(140));
                    MainProgress.BeginAnimation(RangeBase.ValueProperty, glide);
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
                AppendLog(ex is InvalidOperationException
                    ? "Ошибка установки: " + ex.Message
                    : "Ошибка установки. Проверь соединение и попробуй снова.");
                ShowToast("Ошибка установки", ToastKind.Err);
            }
            finally
            {
                SetBusy(false);
                RefreshUi();
                Pop(InstallBtn, 0.92);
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
                AppendLog(ex is InvalidOperationException
                    ? "Ошибка удаления: " + ex.Message
                    : "Ошибка удаления. Попробуй снова.");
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

        private void RepoCard_Click(object sender, MouseButtonEventArgs e)
        {
            RefreshUi();
            AnimateView(MainView);
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            AnimateView(LibraryView);
        }

        private void AnimateRepoCard(bool hovered)
        {
            // Steam-like hover: the capsule brightens, lifts a touch and the
            // frame lights up.
            var sc = new DoubleAnimation(hovered ? 1.03 : 1.0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut }
            };
            RepoCardScale.BeginAnimation(ScaleTransform.ScaleXProperty, sc);
            RepoCardScale.BeginAnimation(ScaleTransform.ScaleYProperty, sc);

            var glow = new DoubleAnimation(hovered ? 1 : 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = Out };
            RepoHover.BeginAnimation(OpacityProperty, glow);

            Color normal = Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF);
            Color hot = Color.FromArgb(0x99, 0xF0, 0xF0, 0xF2);
            var br = new SolidColorBrush(hovered ? normal : hot);
            RepoCard.BorderBrush = br;
            br.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(hovered ? hot : normal, Quick) { EasingFunction = Out });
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
            // "" = cancelled, null = dialog unavailable, otherwise a path.
            string? picked = TryShowFolderDialog();
            if (string.IsNullOrEmpty(picked))
                return;

            try
            {
                bool looks = GameLocator.LooksLikeGame(picked);
                SetGameRoot(picked, notify: true);
                AppendLog("Папка игры: " + picked +
                          (looks ? "" : "  (похоже, это не игра — но можно установить)"));
                if (!looks)
                    ShowToast("Папка не похожа на игру, но подойдёт", ToastKind.Warn);
            }
            catch (Exception ex)
            {
                AppendLog("Не удалось выбрать папку: " + ex.Message);
            }
        }

        private string? TryShowFolderDialog()
        {
            // Modern WPF picker (.NET 8). Anything it throws is caught:
            // a broken dialog must never crash the loader.
            try
            {
                var dlg = new OpenFolderDialog { Title = "Выбери папку игры R.E.P.O." };
                try
                {
                    if (_gameRoot != null && Directory.Exists(_gameRoot))
                        dlg.InitialDirectory = Path.GetFullPath(_gameRoot);
                }
                catch
                {
                    // A bad start directory must not break the dialog.
                }

                bool? ok = dlg.ShowDialog(this);
                return ok == true ? dlg.FolderName : "";
            }
            catch (Exception ex)
            {
                AppendLog("Выбор папки недоступен: " + ex.Message);
                ShowToast("Перетащи папку игры прямо в окно", ToastKind.Info);
                return null;
            }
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
                AppendLog("Ключ передан игре.");
            }
            catch (Exception ex)
            {
                AppendLog("Не удалось передать ключ: " + ex.Message);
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

            if (busy)
                StartShine();
            else
                StopShine();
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
        // spring slide from the bottom-right, fade out and drop. Never
        // overflows the window.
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

            var tf = new TranslateTransform(28, 14);
            slip.RenderTransform = tf;

            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = Out };
            var tx = new DoubleAnimation(28, 0, TimeSpan.FromMilliseconds(340)) { EasingFunction = Spring };
            var ty = new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = Out };
            slip.BeginAnimation(UIElement.OpacityProperty, fadeIn);
            tf.BeginAnimation(TranslateTransform.XProperty, tx);
            tf.BeginAnimation(TranslateTransform.YProperty, ty);

            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(240))
            {
                BeginTime = TimeSpan.FromSeconds(2.8),
                EasingFunction = Out
            };
            var tyOut = new DoubleAnimation(0, 8, TimeSpan.FromMilliseconds(240))
            {
                BeginTime = TimeSpan.FromSeconds(2.8),
                EasingFunction = Out
            };
            fadeOut.Completed += (s, _) =>
            {
                if (!_closing)
                    ToastHost.Children.Remove(slip);
            };
            slip.BeginAnimation(UIElement.OpacityProperty, fadeOut);
            tf.BeginAnimation(TranslateTransform.YProperty, tyOut);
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
