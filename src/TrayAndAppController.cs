using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace DesktopMemo
{
    public class TrayAndAppController
    {
        private const int HotkeyNewTask = 9001;
        private const int HotkeyToggleAll = 9002;
        private const int HotkeyShowPanel = 9003;
        private const int HotkeyNewSticky = 9004;
        private const int HotkeyVoiceMemo = 9005;

        public StorageService Storage { get; private set; }
        public AppData Data { get; private set; }
        public AppConfig Config { get; private set; }

        private readonly DispatcherTimer _saveDataTimer;
        private readonly DispatcherTimer _saveConfigTimer;
        private readonly DispatcherTimer _reloadWatcherTimer;
        private readonly DispatcherTimer _remoteSyncTimer;
        private readonly DispatcherTimer _remotePushTimer;
        private readonly DispatcherTimer _cloudPushTimer;
        private readonly DispatcherTimer _startupCloudSyncTimer;
        private readonly DispatcherTimer _startupUpdateTimer;
        private readonly ReminderService _reminderService;
        private readonly Dictionary<string, StickyNoteWindow> _stickyWindows = new Dictionary<string, StickyNoteWindow>();

        private DashboardWindow _dashboardWindow;
        private WinForms.NotifyIcon _trayIcon;
        private TrayMenuWindow _trayMenuWindow;
        private DateTime _lastTrayMenuClosedUtc = DateTime.MinValue;
        private HwndSource _hotkeySource;
        private bool _hotkeysPaused = false;
        private uint _activeVoiceVk = 0;
        private VoiceAudioRecorder _voiceRecorder;
        private VoiceMemoOverlayWindow _voiceOverlay;
        private DispatcherTimer _voicePollTimer;
        private DateTime _voiceStartUtc = DateTime.MinValue;
        private bool _voiceHoldMode = false;
        private bool _isVoiceProcessing = false;
        private readonly List<string> _lastVoiceAddedIds = new List<string>();
        private FileSystemWatcher _dataWatcher;
        private DateTime _lastSelfWriteUtc = DateTime.MinValue;
        private AiSortSnapshot _lastAiSnapshot;
        private MemoTask _lastDeletedTask;
        private int _lastDeletedIndex = -1;
        private readonly Dictionary<string, long> _deletedTaskIds = new Dictionary<string, long>();
        private readonly Dictionary<string, long> _deletedNoteIds = new Dictionary<string, long>();
        private readonly Dictionary<string, long> _deletedParcelIds = new Dictionary<string, long>();
        private readonly HashSet<string> _revivedTaskIds = new HashSet<string>();
        private readonly HashSet<string> _revivedParcelIds = new HashSet<string>();
        private List<ParcelItem> _lastParcelUndoItems = new List<ParcelItem>();
        private bool _lastParcelUndoWasDelete = false;
        private List<MemoTask> _lastClearedTasks = new List<MemoTask>();
        private string _lastUndoLabel = "";
        private Action _lastUndoCallback = null;
        private UndoToastWindow _undoToast;
        private SpotlightCaptureWindow _spotlightWindow;
        private long _localDataVersion = 0;
        private long _pushedDataVersion = 0;
        private bool _isRemoteSyncInFlight = false;
        private bool _isCloudSyncInFlight = false;
        private bool _allHiddenByUser = false;

        public bool UseAsyncDiskSave { get; set; }
        public event Action<string> UndoAvailable;

        public bool CanUndoAiSort { get { return _lastAiSnapshot != null; } }
        public bool CanUndoDelete { get { return _lastDeletedTask != null; } }
        public bool CanUndoLastAction { get { return _lastUndoCallback != null; } }
        public string LastUndoLabel { get { return _lastUndoLabel; } }
        public bool HasPendingRemotePush { get { return _localDataVersion > _pushedDataVersion; } }
        public long LocalDataVersion { get { return _localDataVersion; } }
        public string HotkeyWarningMessage { get; private set; }

        public TrayAndAppController(StorageService storage)
        {
            Storage = storage;
            Data = Storage.LoadData();
            Config = Storage.LoadConfig();

            _saveDataTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _saveDataTimer.Tick += delegate
            {
                _saveDataTimer.Stop();
                SaveDataMarkSelf();
            };

            _saveConfigTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _saveConfigTimer.Tick += delegate
            {
                _saveConfigTimer.Stop();
                Storage.SaveConfig(Config);
            };

            _reloadWatcherTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _reloadWatcherTimer.Tick += delegate
            {
                _reloadWatcherTimer.Stop();
                ReloadDataFromDiskExternal();
            };

            _remotePushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _remotePushTimer.Tick += async delegate
            {
                _remotePushTimer.Stop();
                try
                {
                    await AutoPushIfDirtyAsync();
                }
                catch (Exception ex)
                {
                    Storage.LogError("RemotePushTimer", ex);
                }
            };

            _remoteSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _remoteSyncTimer.Tick += async delegate
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(EffectiveCloudServerUrl)
                        && !string.IsNullOrWhiteSpace(Config.CloudAuthToken) && !_isCloudSyncInFlight
                        && !IsAnyWindowImeComposing())
                    {
                        await CloudSyncNowAsync(false);
                    }
                    if (!Config.RemoteSyncEnabled || string.IsNullOrWhiteSpace(Config.RemoteServerUrl) || _isRemoteSyncInFlight) return;
                    if (_localDataVersion > _pushedDataVersion)
                    {
                        await AutoPushIfDirtyAsync();
                    }
                    else if (!IsAnyWindowImeComposing())
                    {
                        await PullFromRemoteServerAsync(false);
                    }
                }
                catch (Exception ex)
                {
                    Storage.LogError("RemoteSyncTimer", ex);
                }
            };

            _cloudPushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
            _cloudPushTimer.Tick += async delegate
            {
                _cloudPushTimer.Stop();
                try
                {
                    if (!string.IsNullOrWhiteSpace(EffectiveCloudServerUrl)
                        && !string.IsNullOrWhiteSpace(Config.CloudAuthToken) && !_isCloudSyncInFlight)
                    {
                        await CloudSyncNowAsync(false);
                    }
                }
                catch (Exception ex)
                {
                    Storage.LogError("CloudPushTimer", ex);
                }
            };

            _startupCloudSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _startupCloudSyncTimer.Tick += async delegate
            {
                _startupCloudSyncTimer.Stop();
                try
                {
                    if (!string.IsNullOrWhiteSpace(EffectiveCloudServerUrl)
                        && !string.IsNullOrWhiteSpace(Config.CloudAuthToken) && !_isCloudSyncInFlight)
                    {
                        await CloudSyncNowAsync(false);
                    }
                }
                catch (Exception ex)
                {
                    Storage.LogError("StartupCloudSyncTimer", ex);
                }
            };

            _startupUpdateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _startupUpdateTimer.Tick += async delegate
            {
                _startupUpdateTimer.Stop();
                try
                {
                    await CheckForUpdatesAndPromptAsync(false);
                }
                catch (Exception ex)
                {
                    Storage.LogError("StartupUpdateTimer", ex);
                }
            };

            _reminderService = new ReminderService();
            _reminderService.GetData = delegate { return Data; };
            _reminderService.GetConfig = delegate { return Config; };
            _reminderService.SaveAndRefresh = delegate
            {
                SaveDataMarkSelf();
                RefreshAllViews();
            };
            _reminderService.RefreshUiTick = delegate
            {
                if (!IsAnyWindowImeComposing()) RefreshAllViews();
            };
        }

        private void SaveDataMarkSelf()
        {
            SaveDataMarkSelf(true);
        }

        private void SaveDataMarkSelf(bool isLocalMutation)
        {
            _lastSelfWriteUtc = DateTime.UtcNow;
            if (UseAsyncDiskSave)
            {
                string rawSnapshot = Storage.SerializeDataCompact(Data);
                Task.Run(delegate
                {
                    try { Storage.WriteRawDataJsonAtomic(rawSnapshot); } catch { }
                });
            }
            else
            {
                Storage.SaveData(Data);
            }
            if (isLocalMutation)
            {
                _localDataVersion++;
                if (Config.RemoteSyncEnabled && !string.IsNullOrWhiteSpace(Config.RemoteServerUrl))
                {
                    _remotePushTimer.Stop();
                    _remotePushTimer.Start();
                }
                if (!string.IsNullOrWhiteSpace(EffectiveCloudServerUrl)
                    && !string.IsNullOrWhiteSpace(Config.CloudAuthToken))
                {
                    _cloudPushTimer.Stop();
                    _cloudPushTimer.Start();
                }
            }
        }

        public void Start(bool startedFromAutoStart)
        {
            Start(startedFromAutoStart, false);
        }

        public void Start(bool startedFromAutoStart, bool isFirstInstall)
        {
            Config.AutoStart = Win32Native.IsAutoStartEnabled();
            Config.CloudServerUrl = EffectiveCloudServerUrl;
            Config.CloudSyncEnabled = true;

            InitializeTrayIcon();
            InitializeHotkeyHost();
            RefreshGlobalHotkeys();
            InitializeDataWatcher();

            _reminderService.Start();
            _remoteSyncTimer.Start();
            if (!string.IsNullOrWhiteSpace(Config.CloudAuthToken) && !string.IsNullOrWhiteSpace(EffectiveCloudServerUrl))
            {
                _startupCloudSyncTimer.Start();
            }
            if (Config.AutoCheckUpdates && !string.IsNullOrWhiteSpace(EffectiveCloudServerUrl))
            {
                _startupUpdateTimer.Start();
            }

            bool needOnboarding = isFirstInstall || Storage.IsFirstLaunch || !Config.HasCompletedOnboarding;

            if (startedFromAutoStart)
            {
                ApplyDisplayModeVisibility();
                if (Config.DisplayMode == "panel")
                {
                    ShowDashboardWindow();
                }
                return;
            }

            var splash = new SplashWindow(Config, delegate
            {
                ApplyDisplayModeVisibility();
                if (Config.DisplayMode == "panel" || needOnboarding)
                {
                    ShowDashboardWindow();
                }
                if (needOnboarding)
                {
                    OpenOnboardingDialog();
                }
            });
            splash.Show();
        }

        public void OpenOnboardingDialog()
        {
            var dlg = new OnboardingDialog(this, delegate
            {
                OpenCloudAccountDialog(false);
            });
            if (_dashboardWindow != null && _dashboardWindow.IsVisible)
            {
                dlg.Owner = _dashboardWindow;
            }
            dlg.ShowDialog();
        }

        public void OpenCloudAccountDialog(bool openWeChatTab = false)
        {
            if (_dashboardWindow != null && _dashboardWindow.IsVisible)
            {
                _dashboardWindow.OpenOrToggleAccountPopover(openWeChatTab, false);
                return;
            }
            var dlg = new CloudAccountDialog(this, delegate
            {
                if (_dashboardWindow != null) _dashboardWindow.ApplyThemeAndRefreshAll();
                RefreshAllViews();
            }, openWeChatTab);
            dlg.ShowDialog();
        }

        public void Shutdown()
        {
            _saveDataTimer.Stop();
            _saveConfigTimer.Stop();
            _reloadWatcherTimer.Stop();
            _remotePushTimer.Stop();
            _cloudPushTimer.Stop();
            _startupCloudSyncTimer.Stop();
            _startupUpdateTimer.Stop();
            _remoteSyncTimer.Stop();
            _reminderService.Stop();
            CleanupVoiceSession(true);

            if (_dataWatcher != null)
            {
                _dataWatcher.EnableRaisingEvents = false;
                _dataWatcher.Dispose();
                _dataWatcher = null;
            }

            SaveDataMarkSelf(false);
            Storage.SaveConfig(Config);

            UnregisterAllHotkeys();
            if (_hotkeySource != null)
            {
                _hotkeySource.Dispose();
                _hotkeySource = null;
            }
            if (_trayMenuWindow != null)
            {
                try { _trayMenuWindow.SafeClose(); } catch { }
                _trayMenuWindow = null;
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            foreach (StickyNoteWindow w in _stickyWindows.Values.ToList())
            {
                try { w.Close(); } catch { }
            }
            _stickyWindows.Clear();

            CloseUndoToast();

            if (_dashboardWindow != null)
            {
                try { _dashboardWindow.Close(); } catch { }
                _dashboardWindow = null;
            }
        }

        private void InitializeDataWatcher()
        {
            try
            {
                Storage.EnsureDirectories();
                _dataWatcher = new FileSystemWatcher(Storage.DataDirectory, "data.json");
                _dataWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
                _dataWatcher.Changed += OnExternalDataChanged;
                _dataWatcher.Created += OnExternalDataChanged;
                _dataWatcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        private void OnExternalDataChanged(object sender, FileSystemEventArgs e)
        {
            if ((DateTime.UtcNow - _lastSelfWriteUtc).TotalMilliseconds < 1400) return;
            if (Application.Current != null && !Application.Current.Dispatcher.HasShutdownStarted)
            {
                Application.Current.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _reloadWatcherTimer.Stop();
                    _reloadWatcherTimer.Start();
                }));
            }
        }

        private void ReloadDataFromDiskExternal()
        {
            if ((DateTime.UtcNow - _lastSelfWriteUtc).TotalMilliseconds < 1400) return;
            Data = Storage.LoadData();
            ApplyDisplayModeVisibility();
            RefreshAllViews();
        }

        public void ScheduleSave()
        {
            _saveDataTimer.Stop();
            _saveDataTimer.Start();
        }

        public void ScheduleConfigSave()
        {
            _saveConfigTimer.Stop();
            _saveConfigTimer.Start();
        }

        public void SaveAllNow()
        {
            _saveDataTimer.Stop();
            _saveConfigTimer.Stop();
            SaveDataMarkSelf();
            Storage.SaveConfig(Config);
        }

        public void ApplyAppearanceToAllWindows()
        {
            if (_dashboardWindow != null)
            {
                _dashboardWindow.ApplyThemeAndRefreshAll();
            }
            foreach (StickyNoteWindow w in _stickyWindows.Values)
            {
                w.ApplyThemeAndContent();
            }
        }

        public void RefreshAllViews()
        {
            if (_dashboardWindow != null)
            {
                _dashboardWindow.RefreshDataViews();
            }

            foreach (StickyNoteWindow w in _stickyWindows.Values)
            {
                w.RefreshTasksOnly();
            }
        }

        public void SetDisplayMode(string mode)
        {
            if (mode != "panel" && mode != "sticky" && mode != "both") mode = "both";
            Config.DisplayMode = mode;
            if (mode == "panel" || mode == "both") Config.PanelVisible = true;
            _allHiddenByUser = false;

            if ((mode == "sticky" || mode == "both") && Data.StickyNotes.Count == 0)
            {
                var starter = new StickyNote();
                starter.Title = "桌面便签";
                starter.ShowScratchpad = false;
                Data.StickyNotes.Add(starter);
                SaveDataMarkSelf();
            }
            else if (mode == "sticky" || mode == "both")
            {
                bool anyVisible = Data.StickyNotes.Any(n => n.Visible);
                if (!anyVisible && Data.StickyNotes.Count > 0)
                {
                    Data.StickyNotes[0].Visible = true;
                    SaveDataMarkSelf();
                }
            }

            ApplyDisplayModeVisibility();
            ScheduleConfigSave();
        }

        public bool IsAnyWindowImeComposing()
        {
            if (_dashboardWindow != null && _dashboardWindow.IsImeComposing) return true;
            foreach (StickyNoteWindow w in _stickyWindows.Values)
            {
                if (w != null && w.IsImeComposing) return true;
            }
            return false;
        }

        public void ApplyDisplayModeVisibility()
        {
            if (_allHiddenByUser)
            {
                if (_dashboardWindow != null) _dashboardWindow.Hide();
                foreach (StickyNoteWindow w in _stickyWindows.Values) w.Hide();
                return;
            }

            bool showPanel = (Config.DisplayMode == "panel" || Config.DisplayMode == "both") && Config.PanelVisible;
            bool showStickies = Config.DisplayMode == "sticky" || Config.DisplayMode == "both";

            if (showPanel)
            {
                EnsureDashboardWindow();
                bool wasVisible = _dashboardWindow.IsVisible;
                if (!wasVisible) _dashboardWindow.Show();
                if (!wasVisible) _dashboardWindow.ApplyPinModeNow();
                else _dashboardWindow.EnsurePinModeApplied();
                _dashboardWindow.ApplyThemeAndRefreshAll();
            }
            else if (_dashboardWindow != null)
            {
                _dashboardWindow.Hide();
            }

            SyncStickyNoteWindows(showStickies);
        }

        public void ShowDashboardWindow()
        {
            _allHiddenByUser = false;
            Config.PanelVisible = true;
            if (Config.DisplayMode == "sticky")
            {
                Config.DisplayMode = "both";
            }
            EnsureDashboardWindow();
            _dashboardWindow.Show();
            _dashboardWindow.ApplyPinModeNow();
            _dashboardWindow.ApplyThemeAndRefreshAll();
            _dashboardWindow.Activate();
            ScheduleConfigSave();
        }

        public void HideDashboardWindow()
        {
            Config.PanelVisible = false;
            if (_dashboardWindow != null) _dashboardWindow.Hide();
            ScheduleConfigSave();
        }

        public void ToggleShowHideAll()
        {
            _allHiddenByUser = !_allHiddenByUser;
            ApplyDisplayModeVisibility();
        }

        public void WakeupFromSecondInstance()
        {
            _allHiddenByUser = false;
            ShowDashboardWindow();
            SyncStickyNoteWindows(Config.DisplayMode == "sticky" || Config.DisplayMode == "both");
        }

        private void EnsureDashboardWindow()
        {
            if (_dashboardWindow == null)
            {
                _dashboardWindow = new DashboardWindow(this);
            }
        }

        private void SyncStickyNoteWindows(bool allowShow)
        {
            var validIds = new HashSet<string>(Data.StickyNotes.Select(n => n.Id));
            foreach (string existingId in _stickyWindows.Keys.ToList())
            {
                if (!validIds.Contains(existingId))
                {
                    try { _stickyWindows[existingId].Close(); } catch { }
                    _stickyWindows.Remove(existingId);
                }
            }

            for (int i = 0; i < Data.StickyNotes.Count; i++)
            {
                StickyNote note = Data.StickyNotes[i];
                bool shouldShow = allowShow && note.Visible;
                StickyNoteWindow win;
                if (!_stickyWindows.TryGetValue(note.Id, out win))
                {
                    if (!shouldShow) continue;
                    win = new StickyNoteWindow(note, this);
                    _stickyWindows[note.Id] = win;
                }
                else
                {
                    win.RebindNote(note);
                }

                if (shouldShow)
                {
                    bool wasVisible = win.IsVisible;
                    if (!wasVisible) win.AnimateShow();
                    else win.EnsurePinModeApplied();
                    win.ApplyThemeAndContent();
                }
                else
                {
                    if (win.IsVisible) win.AnimateHide();
                }
            }
        }

        public StickyNote CreateNewStickyNote(string filterMode)
        {
            return CreateNewStickyNote(filterMode, false);
        }

        public StickyNote CreateNewStickyNote(string filterMode, bool showScratchpad)
        {
            int offset = (Data.StickyNotes.Count % 6) * 28;
            var note = new StickyNote();
            note.FilterMode = string.IsNullOrEmpty(filterMode) ? "custom" : filterMode;
            note.ShowScratchpad = showScratchpad;
            note.Left = 60 + offset;
            note.Top = 80 + offset;
            note.Visible = true;

            if (note.FilterMode == "all")
            {
                note.Title = "全部日程清单";
                note.Theme = "notion_light";
            }
            else if (note.FilterMode == "q1")
            {
                note.Title = "Q1 重要且紧急";
                note.Theme = "rose_flat";
            }
            else if (note.FilterMode == "q2")
            {
                note.Title = "Q2 重要不紧急";
                note.Theme = "nord_slate";
            }
            else if (note.FilterMode == "q3")
            {
                note.Title = "Q3 紧急不重要";
                note.Theme = "claude_warm";
            }
            else if (note.FilterMode == "q4")
            {
                note.Title = "Q4 稍后清理";
                note.Theme = "matcha_flat";
            }
            else
            {
                note.Title = "桌面便签 " + (Data.StickyNotes.Count + 1);
                note.Theme = ThemeService.ThemeKeys[Data.StickyNotes.Count % ThemeService.ThemeKeys.Length];
            }

            Data.StickyNotes.Add(note);
            if (Config.DisplayMode == "panel") Config.DisplayMode = "both";
            _allHiddenByUser = false;

            SaveDataMarkSelf();
            ScheduleConfigSave();
            ApplyDisplayModeVisibility();
            return note;
        }

        public void PinOrShowQuadrantSticky(int quadrant)
        {
            string mode = "q" + MemoTask.ClampQuadrant(quadrant);
            StickyNote existing = Data.StickyNotes.FirstOrDefault(n => n.FilterMode == mode);
            if (existing != null)
            {
                existing.Visible = true;
                if (Config.DisplayMode == "panel") Config.DisplayMode = "both";
                _allHiddenByUser = false;
                SaveDataMarkSelf();
                ApplyDisplayModeVisibility();
            }
            else
            {
                CreateNewStickyNote(mode, false);
            }
        }

        public void SetStickyNoteVisible(string noteId, bool visible)
        {
            StickyNote note = Data.StickyNotes.FirstOrDefault(n => n.Id == noteId);
            if (note == null) return;
            note.Visible = visible;
            SaveDataMarkSelf();
            ApplyDisplayModeVisibility();
            RefreshAllViews();
        }

        public void SetAllStickiesVisible(bool visible)
        {
            if (visible && Data.StickyNotes.Count == 0)
            {
                CreateNewStickyNote("custom", false);
                return;
            }
            for (int i = 0; i < Data.StickyNotes.Count; i++)
            {
                Data.StickyNotes[i].Visible = visible;
            }
            if (visible && Config.DisplayMode == "panel") Config.DisplayMode = "both";
            _allHiddenByUser = false;
            SaveDataMarkSelf();
            ApplyDisplayModeVisibility();
            RefreshAllViews();
        }

        public void SetAllPinToDesktop()
        {
            Config.PanelPinMode = "desktop";
            if (_dashboardWindow != null) _dashboardWindow.ApplyPinModeNow();
            for (int i = 0; i < Data.StickyNotes.Count; i++)
            {
                Data.StickyNotes[i].PinMode = "desktop";
            }
            foreach (StickyNoteWindow w in _stickyWindows.Values)
            {
                w.ApplyPinModeNow();
            }
            SaveAllNow();
        }

        // Bug 1 fix: ONLY lock/unlock sticky notes, NEVER touch Dashboard PanelLocked!
        public void SetAllStickiesLocked(bool locked)
        {
            for (int i = 0; i < Data.StickyNotes.Count; i++)
            {
                Data.StickyNotes[i].Locked = locked;
            }
            foreach (StickyNoteWindow w in _stickyWindows.Values)
            {
                w.ApplyThemeAndContent();
            }
            if (_dashboardWindow != null) _dashboardWindow.RefreshStickiesManagerView();
            SaveDataMarkSelf();
        }

        public void SetAllLocked(bool locked)
        {
            Config.PanelLocked = locked;
            SetAllStickiesLocked(locked);
            if (_dashboardWindow != null) _dashboardWindow.ApplyThemeAndRefreshAll();
            SaveAllNow();
        }

        public void DeleteStickyNote(string noteId)
        {
            long nowMs = GetUtcUnixMs();
            _deletedNoteIds[noteId] = nowMs;
            List<MemoTask> removedTasks = Data.Tasks.Where(t => t.NoteId == noteId).ToList();
            for (int i = 0; i < removedTasks.Count; i++)
            {
                _deletedTaskIds[removedTasks[i].Id] = nowMs;
                _revivedTaskIds.Remove(removedTasks[i].Id);
            }
            Data.StickyNotes.RemoveAll(n => n.Id == noteId);
            Data.Tasks.RemoveAll(t => t.NoteId == noteId);
            StickyNoteWindow win;
            if (_stickyWindows.TryGetValue(noteId, out win))
            {
                _stickyWindows.Remove(noteId);
                try { win.AnimateClose(); } catch { }
            }
            SaveDataMarkSelf();
            RefreshAllViews();
        }

        private static string NowUtcIso()
        {
            return DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        }

        private static long GetUtcUnixMs()
        {
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            return (long)(DateTime.UtcNow - epoch).TotalMilliseconds;
        }

        private static ParcelItem CloneParcel(ParcelItem src)
        {
            if (src == null) return null;
            return new ParcelItem
            {
                Id = src.Id,
                Code = src.Code,
                Station = src.Station,
                Courier = src.Courier,
                Note = src.Note,
                Completed = src.Completed,
                CompletedAtIso = src.CompletedAtIso,
                CreatedAtIso = src.CreatedAtIso,
                UpdatedAtIso = src.UpdatedAtIso
            };
        }

        public void AddParcel(ParcelItem parcel)
        {
            if (parcel == null || string.IsNullOrWhiteSpace(parcel.Code)) return;
            if (Data.Parcels == null) Data.Parcels = new List<ParcelItem>();
            parcel.Code = parcel.Code.Trim();
            parcel.Station = string.IsNullOrWhiteSpace(parcel.Station) ? "待确认驿站" : parcel.Station.Trim();
            parcel.Courier = string.IsNullOrWhiteSpace(parcel.Courier) ? "快递" : parcel.Courier.Trim();
            parcel.Note = (parcel.Note ?? "").Trim();
            parcel.Completed = false;
            parcel.CompletedAtIso = "";
            if (string.IsNullOrWhiteSpace(parcel.CreatedAtIso))
            {
                parcel.CreatedAtIso = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            }
            parcel.UpdatedAtIso = NowUtcIso();
            _deletedParcelIds.Remove(parcel.Id);
            _revivedParcelIds.Add(parcel.Id);
            Data.Parcels.Insert(0, parcel);
            SaveDataMarkSelf();
            RefreshAllViews();
        }

        private void RegisterUndo(string label, Action undoCallback, bool showFallbackToast)
        {
            _lastUndoLabel = label ?? "已执行操作";
            _lastUndoCallback = undoCallback;

            if (_dashboardWindow != null && _dashboardWindow.IsVisible)
            {
                CloseUndoToast();
                Action<string> handler = UndoAvailable;
                if (handler != null) handler(_lastUndoLabel);
            }
            else if (showFallbackToast)
            {
                ShowUnifiedUndoToast(_lastUndoLabel);
            }
        }

        public void UndoLastAction()
        {
            Action cb = _lastUndoCallback;
            _lastUndoCallback = null;
            _lastUndoLabel = "";
            CloseUndoToast();
            if (_dashboardWindow != null) _dashboardWindow.HideInWindowUndoPill();
            if (cb != null) cb();
        }

        private void ShowUnifiedUndoToast(string label)
        {
            CloseUndoToast();
            var toast = new UndoToastWindow(label, Config.PanelTheme, true);
            toast.UndoClicked += delegate { UndoLastAction(); };
            toast.Closed += delegate
            {
                if (_undoToast == toast) _undoToast = null;
            };
            _undoToast = toast;
            toast.Show();
            toast.PositionBottomRight();
        }

        public void CompleteParcelWithUndo(string parcelId, bool showToast)
        {
            if (Data.Parcels == null) return;
            ParcelItem hit = Data.Parcels.FirstOrDefault(p => p.Id == parcelId);
            if (hit == null) return;
            _lastParcelUndoItems.Clear();
            _lastParcelUndoItems.Add(CloneParcel(hit));
            _lastParcelUndoWasDelete = false;
            hit.Completed = true;
            hit.CompletedAtIso = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            hit.UpdatedAtIso = NowUtcIso();
            SaveDataMarkSelf();
            RefreshAllViews();
            RegisterUndo("已取走「" + hit.Code + "」", delegate { UndoLastParcelAction(); }, showToast);
        }

        public void RestoreParcel(string parcelId)
        {
            if (Data.Parcels == null) return;
            ParcelItem hit = Data.Parcels.FirstOrDefault(p => p.Id == parcelId);
            if (hit == null) return;
            hit.Completed = false;
            hit.CompletedAtIso = "";
            hit.UpdatedAtIso = NowUtcIso();
            _deletedParcelIds.Remove(hit.Id);
            _revivedParcelIds.Add(hit.Id);
            SaveDataMarkSelf();
            RefreshAllViews();
        }

        public void ClearCompletedParcelsWithUndo(bool showToast)
        {
            if (Data.Parcels == null) return;
            List<ParcelItem> done = Data.Parcels.Where(p => p != null && p.Completed).ToList();
            if (done.Count == 0) return;
            _lastParcelUndoItems.Clear();
            long nowMs = GetUtcUnixMs();
            for (int i = 0; i < done.Count; i++)
            {
                _lastParcelUndoItems.Add(CloneParcel(done[i]));
                _deletedParcelIds[done[i].Id] = nowMs;
                _revivedParcelIds.Remove(done[i].Id);
            }
            _lastParcelUndoWasDelete = true;
            Data.Parcels.RemoveAll(p => p != null && p.Completed);
            SaveDataMarkSelf();
            RefreshAllViews();
            RegisterUndo(string.Format("已清空 {0} 条已取记录", done.Count), delegate { UndoLastParcelAction(); }, showToast);
        }

        public void UndoLastParcelAction()
        {
            if (_lastParcelUndoItems.Count == 0) return;
            if (Data.Parcels == null) Data.Parcels = new List<ParcelItem>();
            string bumpIso = NowUtcIso();
            for (int i = 0; i < _lastParcelUndoItems.Count; i++)
            {
                ParcelItem snap = _lastParcelUndoItems[i];
                snap.UpdatedAtIso = bumpIso;
                if (_lastParcelUndoWasDelete)
                {
                    _deletedParcelIds.Remove(snap.Id);
                    _revivedParcelIds.Add(snap.Id);
                }
                ParcelItem existing = Data.Parcels.FirstOrDefault(p => p.Id == snap.Id);
                if (existing != null)
                {
                    existing.Code = snap.Code;
                    existing.Station = snap.Station;
                    existing.Courier = snap.Courier;
                    existing.Note = snap.Note;
                    existing.Completed = snap.Completed;
                    existing.CompletedAtIso = snap.CompletedAtIso;
                    existing.UpdatedAtIso = bumpIso;
                }
                else
                {
                    Data.Parcels.Insert(0, snap);
                }
            }
            _lastParcelUndoItems.Clear();
            _lastParcelUndoWasDelete = false;
            SaveDataMarkSelf();
            RefreshAllViews();
        }

        private void ShowParcelUndoToast(string label)
        {
            CloseUndoToast();
            var toast = new UndoToastWindow(label, Config.PanelTheme, true);
            toast.UndoClicked += delegate { UndoLastParcelAction(); };
            toast.Closed += delegate
            {
                if (_undoToast == toast) _undoToast = null;
            };
            _undoToast = toast;
            toast.Show();
            toast.PositionBottomRight();
        }

        public void AddTask(MemoTask task)
        {
            if (task == null) return;
            task.Quadrant = MemoTask.NormalizeQuadrant(task.Quadrant);
            Data.Tasks.Add(task);
            SaveDataMarkSelf();
            RefreshAllViews();
            _reminderService.CheckDueReminders();
        }

        public void AddTasksBatch(List<MemoTask> tasks)
        {
            if (tasks == null || tasks.Count == 0) return;
            for (int i = 0; i < tasks.Count; i++)
            {
                tasks[i].Quadrant = MemoTask.NormalizeQuadrant(tasks[i].Quadrant);
                Data.Tasks.Add(tasks[i]);
            }
            SaveDataMarkSelf();
            RefreshAllViews();
            _reminderService.CheckDueReminders();
        }

        public void ToggleTaskCompleted(string taskId, bool completed)
        {
            MemoTask task = Data.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) return;
            bool wasCompleted = task.Completed;
            task.Completed = completed;
            task.CompletedAtIso = completed ? DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") : "";
            task.UpdatedAtIso = NowUtcIso();
            SaveDataMarkSelf();
            RefreshAllViews();
            if (completed && !wasCompleted)
            {
                string shortTitle = string.IsNullOrWhiteSpace(task.Title) ? "待办" : task.Title.Trim();
                if (shortTitle.Length > 14) shortTitle = shortTitle.Substring(0, 14) + "…";
                string capId = task.Id;
                RegisterUndo("已完成「" + shortTitle + "」", delegate { RestoreTaskIncomplete(capId); }, true);
            }
        }

        private void RestoreTaskIncomplete(string taskId)
        {
            MemoTask task = Data.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) return;
            task.Completed = false;
            task.CompletedAtIso = "";
            task.UpdatedAtIso = NowUtcIso();
            SaveDataMarkSelf();
            RefreshAllViews();
        }

        public void SaveTaskEdits(MemoTask task, bool refreshViews)
        {
            if (task == null) return;
            task.Quadrant = MemoTask.NormalizeQuadrant(task.Quadrant);
            task.UpdatedAtIso = NowUtcIso();
            SaveDataMarkSelf();
            _reminderService.CheckDueReminders();
            if (refreshViews) RefreshAllViews();
        }

        public void MoveTaskQuadrant(string taskId, int quadrant)
        {
            MemoTask task = Data.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) return;
            task.Quadrant = MemoTask.NormalizeQuadrant(quadrant);
            task.UpdatedAtIso = NowUtcIso();
            SaveDataMarkSelf();
            RefreshAllViews();
        }

        public void RequestDeleteTask(string taskId, Window owner)
        {
            DeleteTaskWithUndo(taskId, true);
        }

        public void DeleteTask(string taskId)
        {
            DeleteTaskWithUndo(taskId, false);
        }

        public void DeleteTaskWithUndo(string taskId, bool showToast)
        {
            int idx = Data.Tasks.FindIndex(t => t.Id == taskId);
            if (idx < 0) return;

            _lastDeletedTask = Data.Tasks[idx];
            _lastDeletedIndex = idx;
            _deletedTaskIds[_lastDeletedTask.Id] = GetUtcUnixMs();
            _revivedTaskIds.Remove(_lastDeletedTask.Id);
            string shortTitle = string.IsNullOrWhiteSpace(_lastDeletedTask.Title) ? "未命名日程" : _lastDeletedTask.Title.Trim();
            if (shortTitle.Length > 14) shortTitle = shortTitle.Substring(0, 14) + "…";
            Data.Tasks.RemoveAt(idx);
            SaveDataMarkSelf();
            RefreshAllViews();

            RegisterUndo("已删除「" + shortTitle + "」", delegate { UndoLastDeletedTask(); }, showToast);
        }

        public void UndoLastDeletedTask()
        {
            if (_lastDeletedTask == null) return;
            MemoTask restore = _lastDeletedTask;
            int idx = _lastDeletedIndex;
            _lastDeletedTask = null;
            _lastDeletedIndex = -1;

            restore.UpdatedAtIso = NowUtcIso();
            _deletedTaskIds.Remove(restore.Id);
            _revivedTaskIds.Add(restore.Id);
            if (!Data.Tasks.Any(t => t.Id == restore.Id))
            {
                int insertIdx = idx < 0 ? Data.Tasks.Count : Math.Min(idx, Data.Tasks.Count);
                Data.Tasks.Insert(insertIdx, restore);
            }
            SaveDataMarkSelf();
            RefreshAllViews();
            _reminderService.CheckDueReminders();
        }

        private void ShowUndoToast(string title)
        {
            CloseUndoToast();
            var toast = new UndoToastWindow(title, Config.PanelTheme);
            toast.UndoClicked += delegate { UndoLastDeletedTask(); };
            toast.Closed += delegate
            {
                if (_undoToast == toast) _undoToast = null;
            };
            _undoToast = toast;
            toast.Show();
            toast.PositionBottomRight();
        }

        private void CloseUndoToast()
        {
            if (_undoToast != null)
            {
                UndoToastWindow prev = _undoToast;
                _undoToast = null;
                try { prev.Close(); } catch { }
            }
        }

        public void ClearCompletedTasks()
        {
            List<MemoTask> done = Data.Tasks.Where(t => t != null && t.Completed).ToList();
            if (done.Count == 0) return;
            _lastClearedTasks = done;
            long nowMs = GetUtcUnixMs();
            for (int i = 0; i < done.Count; i++)
            {
                _deletedTaskIds[done[i].Id] = nowMs;
                _revivedTaskIds.Remove(done[i].Id);
            }
            Data.Tasks.RemoveAll(t => t != null && t.Completed);
            SaveDataMarkSelf();
            RefreshAllViews();
            RegisterUndo(string.Format("已清理 {0} 条已完成待办", done.Count), delegate
            {
                if (_lastClearedTasks == null || _lastClearedTasks.Count == 0) return;
                string bumpIso = NowUtcIso();
                for (int i = 0; i < _lastClearedTasks.Count; i++)
                {
                    MemoTask t = _lastClearedTasks[i];
                    t.UpdatedAtIso = bumpIso;
                    _deletedTaskIds.Remove(t.Id);
                    _revivedTaskIds.Add(t.Id);
                    if (!Data.Tasks.Any(x => x.Id == t.Id))
                    {
                        Data.Tasks.Add(t);
                    }
                }
                _lastClearedTasks = new List<MemoTask>();
                SaveDataMarkSelf();
                RefreshAllViews();
            }, true);
        }

        public bool OpenNewTaskDialog(MemoTask template, Window owner)
        {
            MemoTask draft = template ?? new MemoTask();
            var dlg = new TaskEditDialog(draft, true, Data.StickyNotes, Config.PanelTheme, Config.UiScale, Config.PanelFontSize, Storage);
            if (owner != null && owner.IsVisible) dlg.Owner = owner;
            if (dlg.ShowDialog() == true)
            {
                AddTask(draft);
                return true;
            }
            return false;
        }

        public void OpenEditTaskDialog(MemoTask task, Window owner)
        {
            if (task == null) return;
            var dlg = new TaskEditDialog(task, false, Data.StickyNotes, Config.PanelTheme, Config.UiScale, Config.PanelFontSize, Storage);
            if (owner != null && owner.IsVisible) dlg.Owner = owner;
            if (dlg.ShowDialog() == true)
            {
                if (dlg.DeleteRequested)
                {
                    DeleteTaskWithUndo(task.Id, true);
                }
                else
                {
                    task.UpdatedAtIso = NowUtcIso();
                    SaveDataMarkSelf();
                    RefreshAllViews();
                    _reminderService.CheckDueReminders();
                }
            }
        }

        public void OpenChatExtractDialog(string targetNoteId, Window owner)
        {
            var dlg = new ChatExtractDialog(this, targetNoteId);
            if (owner != null && owner.IsVisible) dlg.Owner = owner;
            dlg.ShowDialog();
        }

        public void OpenChatExtractDialogWithVoice(string transcript, List<AiExtractedTask> tasks)
        {
            var dlg = new ChatExtractDialog(this, "");
            if (_dashboardWindow != null && _dashboardWindow.IsVisible) dlg.Owner = _dashboardWindow;
            dlg.PreloadVoiceResult(transcript, tasks);
            dlg.ShowDialog();
        }

        public bool OpenMisImportDialog(Window owner)
        {
            var dlg = new MisImportDialog(this);
            if (owner != null && owner.IsVisible) dlg.Owner = owner;
            return dlg.ShowDialog() == true;
        }

        public void SaveTimetable(TimetableData tt)
        {
            if (tt == null) return;
            Data.Timetable = tt;
            Config.MisEnabled = true;
            SaveDataMarkSelf();
            Storage.SaveConfig(Config);
            RebuildTrayMenu();
            if (_dashboardWindow != null)
            {
                _dashboardWindow.UpdateMisTabVisibility();
                _dashboardWindow.ApplyThemeAndRefreshAll();
            }
            foreach (StickyNoteWindow w in _stickyWindows.Values)
            {
                w.ApplyThemeAndContent();
            }
        }

        public List<Rect> GetOtherStickyWindowRects(string excludeNoteId)
        {
            var rects = new List<Rect>();
            foreach (KeyValuePair<string, StickyNoteWindow> kv in _stickyWindows)
            {
                if (string.Equals(kv.Key, excludeNoteId, StringComparison.Ordinal)) continue;
                StickyNoteWindow w = kv.Value;
                if (w != null && w.IsVisible && w.ActualWidth > 0 && w.ActualHeight > 0)
                {
                    rects.Add(new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight));
                }
            }
            return rects;
        }

        public void OpenOrFocusParcelsStickyNote()
        {
            StickyNote existing = Data.StickyNotes.FirstOrDefault(n => n.FilterMode == "parcels");
            if (existing != null)
            {
                existing.Visible = true;
                if (Config.DisplayMode == "panel") Config.DisplayMode = "both";
                _allHiddenByUser = false;
                SaveDataMarkSelf();
                ApplyDisplayModeVisibility();
                StickyNoteWindow win;
                if (_stickyWindows.TryGetValue(existing.Id, out win))
                {
                    win.ApplyThemeAndContent();
                    try { win.Activate(); } catch { }
                }
            }
            else
            {
                int offset = Data.StickyNotes.Count * 28;
                var note = new StickyNote
                {
                    Title = "取件盒",
                    FilterMode = "parcels",
                    ShowScratchpad = false,
                    Theme = Config.PanelTheme,
                    Left = Math.Max(40, 120 + offset),
                    Top = Math.Max(40, 120 + offset),
                    Width = 310,
                    Height = 340,
                    Visible = true
                };
                if (Config.DisplayMode == "panel") Config.DisplayMode = "both";
                _allHiddenByUser = false;
                Data.StickyNotes.Add(note);
                SaveDataMarkSelf();
                ApplyDisplayModeVisibility();
                RefreshAllViews();
            }
        }

        public void OpenOrFocusTimetableStickyNote()
        {
            StickyNote existing = Data.StickyNotes.FirstOrDefault(n => n.FilterMode == "timetable");
            if (existing != null)
            {
                existing.Visible = true;
                if (Config.DisplayMode == "panel") Config.DisplayMode = "both";
                _allHiddenByUser = false;
                SaveDataMarkSelf();
                ApplyDisplayModeVisibility();
                StickyNoteWindow win;
                if (_stickyWindows.TryGetValue(existing.Id, out win))
                {
                    win.ApplyThemeAndContent();
                    try { win.Activate(); } catch { }
                }
            }
            else
            {
                int offset = Data.StickyNotes.Count * 28;
                var note = new StickyNote
                {
                    Title = "课程表",
                    FilterMode = "timetable",
                    ShowScratchpad = false,
                    Theme = Config.PanelTheme,
                    Left = Math.Max(40, 80 + offset),
                    Top = Math.Max(40, 80 + offset),
                    Width = 310,
                    Height = 360
                };
                Data.StickyNotes.Add(note);
                if (Config.DisplayMode == "panel") Config.DisplayMode = "both";
                _allHiddenByUser = false;
                SaveDataMarkSelf();
                ApplyDisplayModeVisibility();
                RefreshAllViews();
            }
        }

        public async Task<AiSortOutcome> RunAiSortAsync()
        {
            List<MemoTask> active = Data.Tasks.Where(t => !t.Completed).ToList();
            var snapshot = new AiSortSnapshot { PreviousSortBy = Config.SortBy };
            for (int i = 0; i < active.Count; i++)
            {
                snapshot.Items.Add(new AiSortSnapshotItem
                {
                    Id = active[i].Id,
                    Quadrant = active[i].Quadrant,
                    AiScore = active[i].AiScore,
                    AiReason = active[i].AiReason
                });
            }

            AiSortOutcome outcome = await AiSortService.SortTasksAsync(Config, active, DateTime.Now, Data.Timetable);
            if (!outcome.Success) return outcome;

            _lastAiSnapshot = snapshot;
            var byId = active.ToDictionary(t => t.Id, t => t);
            for (int i = 0; i < outcome.Items.Count; i++)
            {
                AiSortItem res = outcome.Items[i];
                MemoTask target;
                if (byId.TryGetValue(res.Id, out target))
                {
                    target.Quadrant = res.Quadrant;
                    target.AiScore = res.Score;
                    target.AiReason = res.Reason ?? "";
                }
            }

            Config.SortBy = "ai";
            SaveAllNow();
            RefreshAllViews();
            return outcome;
        }

        public void UndoLastAiSort()
        {
            if (_lastAiSnapshot == null) return;
            var byId = Data.Tasks.ToDictionary(t => t.Id, t => t);
            for (int i = 0; i < _lastAiSnapshot.Items.Count; i++)
            {
                AiSortSnapshotItem item = _lastAiSnapshot.Items[i];
                MemoTask target;
                if (byId.TryGetValue(item.Id, out target))
                {
                    target.Quadrant = item.Quadrant;
                    target.AiScore = item.AiScore;
                    target.AiReason = item.AiReason;
                }
            }
            Config.SortBy = _lastAiSnapshot.PreviousSortBy;
            _lastAiSnapshot = null;
            SaveAllNow();
            RefreshAllViews();
        }

        public List<MemoTask> SortTaskList(List<MemoTask> tasks)
        {
            if (tasks == null) return new List<MemoTask>();
            string sortBy = Config.SortBy ?? "ai";

            return tasks.OrderBy(t => t.Completed ? 1 : 0)
                .ThenBy(t =>
                {
                    if (sortBy == "ai") return -t.AiScore;
                    if (sortBy == "quadrant") return t.Quadrant == 0 ? 9 : t.Quadrant;
                    return 0;
                })
                .ThenBy(t =>
                {
                    if (sortBy == "ai" || sortBy == "quadrant") return t.Quadrant == 0 ? 9 : t.Quadrant;
                    return 0;
                })
                .ThenBy(t =>
                {
                    if (sortBy == "created") return -t.GetCreatedAt().Ticks;
                    DateTime? ddl = t.GetDeadline();
                    return ddl.HasValue ? ddl.Value.Ticks : DateTime.MaxValue.Ticks;
                })
                .ThenByDescending(t => t.GetCreatedAt())
                .ToList();
        }

        public bool SetAutoStart(bool enabled, out string error)
        {
            string exePath = Process.GetCurrentProcess().MainModule.FileName;
            bool ok = Win32Native.SetAutoStart(enabled, exePath, out error);
            if (ok)
            {
                Config.AutoStart = enabled;
                ScheduleConfigSave();
            }
            return ok;
        }

        public void OpenDataDirectory()
        {
            try
            {
                Storage.EnsureDirectories();
                Process.Start("explorer.exe", Storage.DataDirectory);
            }
            catch (Exception ex)
            {
                GlassControlStyles.ShowNoticeDialog(_dashboardWindow, "提示", "无法打开数据目录：" + ex.Message, ThemeService.GetPalette(Config.PanelTheme, 0.98), ThemeService.GetScaleMetrics(Config.UiScale, Config.PanelFontSize), true);
            }
        }

        private async Task<string> LoginRemoteServerAsync(HttpClient client, string baseUrl, string password)
        {
            var ser = new JavaScriptSerializer();
            string loginJson = ser.Serialize(new Dictionary<string, object> { { "password", password ?? "" } });
            using (var content = new StringContent(loginJson, Encoding.UTF8, "application/json"))
            using (HttpResponseMessage resp = await client.PostAsync(baseUrl + "/api/login", content))
            {
                string body = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException("登录失败(" + (int)resp.StatusCode + "): " + body);
                }
                var dict = ser.Deserialize<Dictionary<string, object>>(body);
                if (dict != null && dict.ContainsKey("token") && dict["token"] != null)
                {
                    return dict["token"].ToString();
                }
                throw new InvalidOperationException("服务器未返回登录 token");
            }
        }

        public static List<StickyNote> MergePulledStickyNotes(List<StickyNote> localNotes, List<StickyNote> pulledNotes)
        {
            if (pulledNotes == null) return new List<StickyNote>();
            var localById = new Dictionary<string, StickyNote>();
            if (localNotes != null)
            {
                for (int i = 0; i < localNotes.Count; i++)
                {
                    StickyNote ln = localNotes[i];
                    if (ln != null && !string.IsNullOrEmpty(ln.Id) && !localById.ContainsKey(ln.Id))
                    {
                        localById[ln.Id] = ln;
                    }
                }
            }

            for (int i = 0; i < pulledNotes.Count; i++)
            {
                StickyNote remote = pulledNotes[i];
                if (remote == null || string.IsNullOrEmpty(remote.Id)) continue;
                StickyNote local;
                if (localById.TryGetValue(remote.Id, out local))
                {
                    remote.Visible = local.Visible;
                    remote.Left = local.Left;
                    remote.Top = local.Top;
                    remote.Width = local.Width;
                    remote.Height = local.Height;
                    remote.PinMode = local.PinMode;
                    remote.Locked = local.Locked;
                    remote.Collapsed = local.Collapsed;
                    remote.Theme = local.Theme;
                    remote.Opacity = local.Opacity;
                    remote.GlassTransparency = local.GlassTransparency;
                    remote.FontSize = local.FontSize;
                }
            }
            return pulledNotes;
        }

        public Task<string> PullFromRemoteServerAsync()
        {
            return PullFromRemoteServerAsync(true);
        }

        public async Task<string> PullFromRemoteServerAsync(bool isManual)
        {
            string baseUrl = (Config.RemoteServerUrl ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl)) return "⚠ 请先填写远程 Server 地址。";
            if (!isManual && (_isRemoteSyncInFlight || _localDataVersion > _pushedDataVersion))
            {
                return "本地有待推送改动，已跳过拉取";
            }
            if (_isRemoteSyncInFlight) return "正在同步中，请稍候...";

            long versionBeforePull = _localDataVersion;
            _isRemoteSyncInFlight = true;
            try
            {
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    string token = await LoginRemoteServerAsync(client, baseUrl, Config.RemoteServerPassword);
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    string stateBody = await client.GetStringAsync(baseUrl + "/api/state");

                    if (!isManual && _localDataVersion != versionBeforePull)
                    {
                        if (Config.RemoteSyncEnabled && !string.IsNullOrWhiteSpace(Config.RemoteServerUrl))
                        {
                            _remotePushTimer.Stop();
                            _remotePushTimer.Start();
                        }
                        return "本地已有新改动，已保留本地数据";
                    }

                    var ser = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
                    AppData pulled = ser.Deserialize<AppData>(stateBody);
                    if (pulled != null && pulled.Tasks != null)
                    {
                        if (!isManual && IsAnyWindowImeComposing())
                        {
                            return "正在使用输入法编辑，已延迟同步";
                        }

                        List<StickyNote> mergedNotes = (pulled.StickyNotes != null && pulled.StickyNotes.Count > 0)
                            ? MergePulledStickyNotes(Data.StickyNotes, pulled.StickyNotes)
                            : Data.StickyNotes;

                        if (!isManual)
                        {
                            string currentSerialized = ser.Serialize(Data);
                            string candidateSerialized = ser.Serialize(new AppData
                            {
                                SchemaVersion = Data.SchemaVersion,
                                Tasks = pulled.Tasks,
                                StickyNotes = mergedNotes
                            });
                            if (string.Equals(currentSerialized, candidateSerialized, StringComparison.Ordinal))
                            {
                                return "无变更";
                            }
                        }

                        Data.Tasks = pulled.Tasks;
                        if (pulled.StickyNotes != null && pulled.StickyNotes.Count > 0)
                        {
                            Data.StickyNotes = mergedNotes;
                        }
                        SaveDataMarkSelf(false);
                        await DownloadMissingAttachmentsAsync(client, baseUrl, Data);
                        if (isManual)
                        {
                            _pushedDataVersion = _localDataVersion;
                        }
                        ApplyDisplayModeVisibility();
                        RefreshAllViews();
                        return string.Format("✓ 已从服务器同步 {0} 条任务 ({1})", Data.Tasks.Count, DateTime.Now.ToString("HH:mm:ss"));
                    }
                    return "⚠ 服务器返回数据为空。";
                }
            }
            catch (Exception ex)
            {
                return "⚠ 同步失败：" + ex.Message;
            }
            finally
            {
                _isRemoteSyncInFlight = false;
            }
        }

        public async Task<string> PushToRemoteServerAsync()
        {
            string baseUrl = (Config.RemoteServerUrl ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl)) return "⚠ 请先填写远程 Server 地址。";
            if (_isRemoteSyncInFlight) return "正在同步中，请稍候...";

            long versionSnapshot = _localDataVersion;
            _isRemoteSyncInFlight = true;
            try
            {
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    string token = await LoginRemoteServerAsync(client, baseUrl, Config.RemoteServerPassword);
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

                    await UploadTaskAttachmentsAsync(client, baseUrl, Data);

                    var ser = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
                    string json = ser.Serialize(Data);
                    using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
                    using (HttpResponseMessage resp = await client.PostAsync(baseUrl + "/api/sync/replace", content))
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            return "⚠ 推送失败 HTTP " + (int)resp.StatusCode;
                        }
                        _pushedDataVersion = Math.Max(_pushedDataVersion, versionSnapshot);
                        return string.Format("✓ 已推送本地 {0} 条任务到服务器 ({1})", Data.Tasks.Count, DateTime.Now.ToString("HH:mm:ss"));
                    }
                }
            }
            catch (Exception ex)
            {
                return "⚠ 推送失败：" + ex.Message;
            }
            finally
            {
                _isRemoteSyncInFlight = false;
                if (Config.RemoteSyncEnabled && !string.IsNullOrWhiteSpace(Config.RemoteServerUrl) && _localDataVersion > _pushedDataVersion)
                {
                    _remotePushTimer.Stop();
                    _remotePushTimer.Start();
                }
            }
        }

        private async Task UploadTaskAttachmentsAsync(HttpClient client, string baseUrl, AppData data)
        {
            if (data == null || data.Tasks == null) return;
            var uploaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ser = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
            for (int i = 0; i < data.Tasks.Count; i++)
            {
                MemoTask t = data.Tasks[i];
                if (t.AttachmentFiles == null) continue;
                for (int j = 0; j < t.AttachmentFiles.Count; j++)
                {
                    string name = StorageService.SanitizeAttachmentFileName(t.AttachmentFiles[j]);
                    if (string.IsNullOrEmpty(name) || !uploaded.Add(name)) continue;
                    byte[] bytes = Storage.ReadAttachmentBytes(name);
                    if (bytes == null || bytes.Length == 0) continue;

                    try
                    {
                        string payloadJson = ser.Serialize(new Dictionary<string, object>
                        {
                            { "fileName", name },
                            { "dataUrl", ImageAttachmentHelper.ToDataUrl(bytes) }
                        });
                        using (var body = new StringContent(payloadJson, Encoding.UTF8, "application/json"))
                        using (HttpResponseMessage r = await client.PostAsync(baseUrl + "/api/attachments", body))
                        {
                            // Best effort per attachment
                        }
                    }
                    catch { }
                }
            }
        }

        private async Task DownloadMissingAttachmentsAsync(HttpClient client, string baseUrl, AppData data)
        {
            if (data == null || data.Tasks == null) return;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < data.Tasks.Count; i++)
            {
                MemoTask t = data.Tasks[i];
                if (t.AttachmentFiles == null) continue;
                for (int j = 0; j < t.AttachmentFiles.Count; j++)
                {
                    string name = StorageService.SanitizeAttachmentFileName(t.AttachmentFiles[j]);
                    if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                    if (Storage.AttachmentExists(name)) continue;
                    try
                    {
                        byte[] bytes = await client.GetByteArrayAsync(baseUrl + "/api/attachments/" + Uri.EscapeDataString(name));
                        if (bytes != null && bytes.Length > 0)
                        {
                            Storage.SaveAttachmentWithExactName(name, bytes);
                        }
                    }
                    catch { }
                }
            }
        }

        private async Task AutoPushIfDirtyAsync()
        {
            if (Config.RemoteSyncEnabled && !string.IsNullOrWhiteSpace(Config.RemoteServerUrl)
                && !_isRemoteSyncInFlight && _localDataVersion > _pushedDataVersion)
            {
                await PushToRemoteServerAsync();
            }
        }

        private void InitializeTrayIcon()
        {
            _trayIcon = new WinForms.NotifyIcon();
            _trayIcon.Icon = ThemeService.CreateAppTrayIcon();
            _trayIcon.Text = "桌面备忘录 " + AppMeta.VersionTag + " (双击呼出面板)";
            _trayIcon.Visible = true;
            _trayIcon.ContextMenuStrip = null;
            _trayIcon.DoubleClick += delegate { ShowDashboardWindow(); };
            _trayIcon.MouseUp += delegate(object s, WinForms.MouseEventArgs e)
            {
                if (e.Button == WinForms.MouseButtons.Right)
                {
                    ShowTrayContextMenu();
                }
            };
        }

        public void ShowTrayContextMenu()
        {
            if (_trayMenuWindow != null)
            {
                _trayMenuWindow.SafeClose();
                _trayMenuWindow = null;
                _lastTrayMenuClosedUtc = DateTime.UtcNow;
                return;
            }
            if ((DateTime.UtcNow - _lastTrayMenuClosedUtc).TotalMilliseconds < 240)
            {
                return;
            }
            var menu = new TrayMenuWindow(this);
            menu.Closed += delegate
            {
                _lastTrayMenuClosedUtc = DateTime.UtcNow;
                if (_trayMenuWindow == menu) _trayMenuWindow = null;
            };
            _trayMenuWindow = menu;
            menu.ShowAtCursor();
        }

        public void OpenSpotlightCaptureWindow()
        {
            if (_spotlightWindow != null && _spotlightWindow.IsVisible)
            {
                _spotlightWindow.SafeClose();
                _spotlightWindow = null;
                return;
            }
            var win = new SpotlightCaptureWindow(this);
            win.Closed += delegate
            {
                if (_spotlightWindow == win) _spotlightWindow = null;
            };
            _spotlightWindow = win;
            win.Show();
            try { win.Activate(); } catch { }
        }

        public void RebuildTrayMenu()
        {
            if (_trayMenuWindow != null)
            {
                _trayMenuWindow.SafeClose();
                _trayMenuWindow = null;
            }
        }

        private static string FormatMenuLabel(string label, string hotkey)
        {
            return string.IsNullOrWhiteSpace(hotkey) ? label : (label + " (" + hotkey + ")");
        }

        private void InitializeHotkeyHost()
        {
            var parameters = new HwndSourceParameters("DesktopMemoHotkeyHost")
            {
                Width = 0,
                Height = 0,
                WindowStyle = unchecked((int)0x80000000)
            };
            _hotkeySource = new HwndSource(parameters);
            _hotkeySource.AddHook(HotkeyWndProc);
        }

        public void PauseGlobalHotkeys()
        {
            _hotkeysPaused = true;
            UnregisterAllHotkeys();
        }

        public void ResumeGlobalHotkeys()
        {
            _hotkeysPaused = false;
            RefreshGlobalHotkeys();
        }

        public void RefreshGlobalHotkeys()
        {
            HotkeyWarningMessage = "";
            _activeVoiceVk = 0;
            UnregisterAllHotkeys();
            if (_hotkeysPaused || !Config.HotkeysEnabled || _hotkeySource == null) return;

            IntPtr hwnd = _hotkeySource.Handle;
            var warnings = new List<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            TryBindHotkey(hwnd, HotkeyNewTask, "新建日程", Config.HotkeyNewTask, used, warnings);
            TryBindHotkey(hwnd, HotkeyToggleAll, "显隐全部", Config.HotkeyToggleAll, used, warnings);
            TryBindHotkey(hwnd, HotkeyShowPanel, "打开主面板", Config.HotkeyShowPanel, used, warnings);
            TryBindHotkey(hwnd, HotkeyNewSticky, "新建便签", Config.HotkeyNewSticky, used, warnings);

            if (Config.VoiceMemoEnabled)
            {
                uint vVk = TryBindHotkey(hwnd, HotkeyVoiceMemo, "语音备忘", Config.HotkeyVoiceMemo, used, warnings);
                _activeVoiceVk = vVk;
            }

            if (warnings.Count > 0)
            {
                HotkeyWarningMessage = string.Join("；", warnings.ToArray());
            }
            RebuildTrayMenu();
        }

        private static uint TryBindHotkey(
            IntPtr hwnd,
            int id,
            string label,
            string spec,
            HashSet<string> used,
            List<string> warnings)
        {
            if (string.IsNullOrWhiteSpace(spec)) return 0;
            uint mods;
            uint vk;
            string norm;
            if (!Win32Native.ParseHotkeyString(spec, out mods, out vk, out norm))
            {
                warnings.Add(label + " 快捷键格式无效(" + spec + ")");
                return 0;
            }
            if (!used.Add(norm))
            {
                warnings.Add(label + " 与其他快捷键冲突(" + norm + ")");
                return 0;
            }
            if (!Win32Native.RegisterHotKey(hwnd, id, mods | Win32Native.MOD_NOREPEAT, vk))
            {
                warnings.Add(label + " (" + norm + ") 注册失败，可能被其他程序占用");
                return 0;
            }
            return vk;
        }

        private void UnregisterAllHotkeys()
        {
            if (_hotkeySource == null) return;
            IntPtr hwnd = _hotkeySource.Handle;
            Win32Native.UnregisterHotKey(hwnd, HotkeyNewTask);
            Win32Native.UnregisterHotKey(hwnd, HotkeyToggleAll);
            Win32Native.UnregisterHotKey(hwnd, HotkeyShowPanel);
            Win32Native.UnregisterHotKey(hwnd, HotkeyNewSticky);
            Win32Native.UnregisterHotKey(hwnd, HotkeyVoiceMemo);
        }

        private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32Native.WM_HOTKEY && !_hotkeysPaused)
            {
                int id = wParam.ToInt32();
                if (id == HotkeyNewTask)
                {
                    OpenSpotlightCaptureWindow();
                    handled = true;
                }
                else if (id == HotkeyToggleAll)
                {
                    ToggleShowHideAll();
                    handled = true;
                }
                else if (id == HotkeyShowPanel)
                {
                    ShowDashboardWindow();
                    handled = true;
                }
                else if (id == HotkeyNewSticky)
                {
                    CreateNewStickyNote("custom", false);
                    handled = true;
                }
                else if (id == HotkeyVoiceMemo)
                {
                    HandleVoiceHotkeyPressed();
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        public void ToggleOrStartVoiceMemoFromMenu()
        {
            if (!EnsureAiConfiguredForVoice()) return;
            if (_isVoiceProcessing) return;
            if (_voiceRecorder != null && _voiceRecorder.IsRecording)
            {
                FinishVoiceMemoAsync();
            }
            else
            {
                StartVoiceMemoRecording(false);
            }
        }

        private void HandleVoiceHotkeyPressed()
        {
            if (!Config.VoiceMemoEnabled) return;
            if (!EnsureAiConfiguredForVoice()) return;
            if (_isVoiceProcessing) return;

            bool isHold = string.Equals(Config.VoiceTriggerMode, "hold", StringComparison.OrdinalIgnoreCase);
            if (_voiceRecorder != null && _voiceRecorder.IsRecording)
            {
                if (!isHold)
                {
                    FinishVoiceMemoAsync();
                }
                return;
            }

            StartVoiceMemoRecording(isHold);
        }

        private bool EnsureAiConfiguredForVoice()
        {
            if (!string.IsNullOrWhiteSpace(Config.AiApiKey)) return true;
            if (_trayMenuWindow != null)
            {
                try { _trayMenuWindow.SafeClose(); } catch { }
                _trayMenuWindow = null;
            }
            if (_trayIcon != null)
            {
                _trayIcon.ShowBalloonTip(3000, "需要先配置 AI", "语音快捷备忘需要先在「AI 与设置」中配置 DeepSeek API Key。", WinForms.ToolTipIcon.Warning);
            }
            ShowDashboardWindow();
            if (_dashboardWindow != null) _dashboardWindow.OpenSettingsTab();
            return false;
        }

        private void StartVoiceMemoRecording(bool isHoldMode)
        {
            CleanupVoiceSession(true);

            var rec = new VoiceAudioRecorder();
            string err;
            if (!rec.Start(out err))
            {
                rec.Dispose();
                if (_trayMenuWindow != null)
            {
                try { _trayMenuWindow.SafeClose(); } catch { }
                _trayMenuWindow = null;
            }
            if (_trayIcon != null)
                {
                    _trayIcon.ShowBalloonTip(3500, "无法启动录音", err, WinForms.ToolTipIcon.Error);
                }
                else
                {
                    GlassControlStyles.ShowNoticeDialog(_dashboardWindow, "语音备忘", err, ThemeService.GetPalette(Config.PanelTheme, 0.98), ThemeService.GetScaleMetrics(Config.UiScale, Config.PanelFontSize), true);
                }
                return;
            }

            _voiceRecorder = rec;
            _voiceHoldMode = isHoldMode;
            _voiceStartUtc = DateTime.UtcNow;

            var overlay = new VoiceMemoOverlayWindow(Config.PanelTheme);
            overlay.SetRecordingHint(string.IsNullOrWhiteSpace(Config.HotkeyVoiceMemo) ? "快捷键" : Config.HotkeyVoiceMemo, isHoldMode);
            overlay.FinishRequested += delegate { FinishVoiceMemoAsync(); };
            overlay.CancelRequested += delegate { CancelVoiceMemoRecording(); };
            overlay.Closed += delegate
            {
                if (_voiceOverlay == overlay) _voiceOverlay = null;
            };
            _voiceOverlay = overlay;
            overlay.Show();

            rec.LevelChanged += delegate(double lv)
            {
                if (Application.Current != null && !Application.Current.Dispatcher.HasShutdownStarted)
                {
                    Application.Current.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_voiceOverlay != null) _voiceOverlay.UpdateAudioLevel(lv);
                    }));
                }
            };

            _voicePollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            _voicePollTimer.Tick += delegate
            {
                if (_voiceRecorder == null || !_voiceRecorder.IsRecording)
                {
                    if (_voicePollTimer != null) _voicePollTimer.Stop();
                    return;
                }
                if (Win32Native.IsVirtualKeyPressed((uint)Win32Native.VK_ESCAPE))
                {
                    CancelVoiceMemoRecording();
                    return;
                }
                if (_voiceHoldMode && _activeVoiceVk != 0)
                {
                    double ms = (DateTime.UtcNow - _voiceStartUtc).TotalMilliseconds;
                    if (ms >= 150 && !Win32Native.IsVirtualKeyPressed(_activeVoiceVk))
                    {
                        if (ms < 320) CancelVoiceMemoRecording();
                        else FinishVoiceMemoAsync();
                    }
                }
            };
            _voicePollTimer.Start();
        }

        private void CancelVoiceMemoRecording()
        {
            CleanupVoiceSession(true);
        }

        private async void FinishVoiceMemoAsync()
        {
            if (_isVoiceProcessing || _voiceRecorder == null) return;
            _isVoiceProcessing = true;

            if (_voicePollTimer != null) { _voicePollTimer.Stop(); _voicePollTimer = null; }
            byte[] wav = _voiceRecorder.StopAndGetWavBytes();
            _voiceRecorder.Dispose();
            _voiceRecorder = null;

            if (wav == null || wav.Length <= 44)
            {
                _isVoiceProcessing = false;
                CleanupVoiceSession(false);
                return;
            }

            if (_voiceOverlay != null)
            {
                _voiceOverlay.SetProcessingState("正在语音转文字…", "使用 DeepSeek ASR 识别中");
            }

            try
            {
                AiTranscriptionOutcome tr = await AiSortService.TranscribeAudioAsync(Config, wav);
                if (!tr.Success)
                {
                    CleanupVoiceSession(false);
                    if (_trayMenuWindow != null)
            {
                try { _trayMenuWindow.SafeClose(); } catch { }
                _trayMenuWindow = null;
            }
            if (_trayIcon != null)
                    {
                        _trayIcon.ShowBalloonTip(4000, "语音转文字失败", tr.ErrorMessage, WinForms.ToolTipIcon.Warning);
                    }
                    return;
                }

                if (_voiceOverlay != null)
                {
                    _voiceOverlay.SetProcessingState("AI 整理日程中…", tr.Text);
                }

                AiChatExtractOutcome ext = await AiSortService.ExtractTasksFromMultimodalAsync(
                    Config, tr.Text, null, DateTime.Now, Data.Timetable);

                List<AiExtractedTask> items = ext.Success ? ext.Tasks : new List<AiExtractedTask>();
                if (items.Count == 0 && !string.IsNullOrWhiteSpace(tr.Text))
                {
                    items.Add(new AiExtractedTask
                    {
                        Title = tr.Text.Length > 45 ? tr.Text.Substring(0, 45) + "..." : tr.Text,
                        Notes = tr.Text.Length > 45 ? tr.Text : "",
                        Quadrant = 0,
                        Selected = true
                    });
                }

                CleanupVoiceSession(false);

                if (Config.VoiceAutoCommit)
                {
                    var addedTasks = new List<MemoTask>();
                    _lastVoiceAddedIds.Clear();
                    for (int i = 0; i < items.Count; i++)
                    {
                        AiExtractedTask item = items[i];
                        var mt = new MemoTask
                        {
                            Title = item.Title,
                            Notes = item.Notes,
                            DeadlineIso = item.DeadlineIso,
                            RemindAtIso = item.RemindAtIso,
                            Quadrant = MemoTask.NormalizeQuadrant(item.Quadrant),
                            AiReason = string.IsNullOrWhiteSpace(item.Reason) ? "语音快捷记录" : ("语音 · " + item.Reason)
                        };
                        addedTasks.Add(mt);
                        _lastVoiceAddedIds.Add(mt.Id);
                    }
                    AddTasksBatch(addedTasks);

                    string firstTitle = addedTasks[0].Title ?? "新日程";
                    if (firstTitle.Length > 12) firstTitle = firstTitle.Substring(0, 12) + "…";
                    string toastMsg = addedTasks.Count == 1
                        ? ("🎙 语音已添加：「" + firstTitle + "」")
                        : string.Format("🎙 语音已添加 {0} 条日程（「{1}」等）", addedTasks.Count, firstTitle);
                    ShowVoiceAddedUndoToast(toastMsg);
                }
                else
                {
                    OpenChatExtractDialogWithVoice(tr.Text, items);
                }
            }
            catch (Exception ex)
            {
                CleanupVoiceSession(false);
                if (_trayMenuWindow != null)
            {
                try { _trayMenuWindow.SafeClose(); } catch { }
                _trayMenuWindow = null;
            }
            if (_trayIcon != null)
                {
                    _trayIcon.ShowBalloonTip(4000, "语音处理异常", ex.Message, WinForms.ToolTipIcon.Warning);
                }
            }
            finally
            {
                _isVoiceProcessing = false;
            }
        }

        private void ShowVoiceAddedUndoToast(string messageText)
        {
            CloseUndoToast();
            var toast = new UndoToastWindow(messageText, Config.PanelTheme, true);
            toast.UndoClicked += delegate { UndoLastVoiceAddedBatch(); };
            toast.Closed += delegate
            {
                if (_undoToast == toast) _undoToast = null;
            };
            _undoToast = toast;
            toast.Show();
            toast.PositionBottomRight();
        }

        private void UndoLastVoiceAddedBatch()
        {
            if (_lastVoiceAddedIds.Count == 0) return;
            var removeSet = new HashSet<string>(_lastVoiceAddedIds);
            _lastVoiceAddedIds.Clear();
            int removed = Data.Tasks.RemoveAll(t => removeSet.Contains(t.Id));
            if (removed > 0)
            {
                SaveDataMarkSelf();
                RefreshAllViews();
            }
        }

        private void CleanupVoiceSession(bool cancelRecorder)
        {
            if (_voicePollTimer != null)
            {
                _voicePollTimer.Stop();
                _voicePollTimer = null;
            }
            if (cancelRecorder && _voiceRecorder != null)
            {
                try { _voiceRecorder.Cancel(); } catch { }
                try { _voiceRecorder.Dispose(); } catch { }
                _voiceRecorder = null;
            }
            if (_voiceOverlay != null)
            {
                VoiceMemoOverlayWindow ov = _voiceOverlay;
                _voiceOverlay = null;
                try { ov.Close(); } catch { }
            }
        }

        public string EffectiveCloudServerUrl
        {
            get { return CloudSyncService.NormalizeBaseUrl(AppMeta.BuiltInCloudServerUrl); }
        }

        public async Task<string> CloudLoginAndSyncAsync(string serverUrl, string email, string password)
        {
            string normUrl = string.IsNullOrWhiteSpace(EffectiveCloudServerUrl)
                ? CloudSyncService.NormalizeBaseUrl(serverUrl)
                : EffectiveCloudServerUrl;
            if (string.IsNullOrEmpty(normUrl)) return "⚠ 未配置内置云端服务器地址。";

            CloudLoginResult login = await CloudSyncService.LoginAsync(normUrl, email, password);
            if (!login.Success)
            {
                return "⚠ 登录失败：" + (login.ErrorMessage ?? "未知错误");
            }

            return await CloudCompleteTokenLoginAsync(normUrl, login.Token, login.Email, login.Nickname, false, "");
        }

        public async Task<string> CloudCompleteTokenLoginAsync(
            string serverUrl,
            string token,
            string email,
            string nickname,
            bool wxBound,
            string wxNickname)
        {
            string normUrl = string.IsNullOrWhiteSpace(EffectiveCloudServerUrl)
                ? CloudSyncService.NormalizeBaseUrl(serverUrl)
                : EffectiveCloudServerUrl;
            if (string.IsNullOrEmpty(normUrl) || string.IsNullOrWhiteSpace(token))
            {
                return "⚠ 登录凭证无效。";
            }

            Config.CloudServerUrl = normUrl;
            Config.CloudUserEmail = email ?? "";
            Config.CloudUserNickname = nickname ?? "";
            Config.CloudAuthToken = token;
            Config.CloudSyncEnabled = true;
            Config.CloudWeChatBound = wxBound;
            Config.CloudWeChatNickname = wxNickname ?? "";
            Storage.SaveConfig(Config);

            CloudConfigResult cfgRes = await CloudSyncService.PullCloudConfigAsync(normUrl, token);
            if (cfgRes.Success && cfgRes.Config != null && cfgRes.ConfigVersion > 0)
            {
                CloudSyncService.ApplyCloudConfigToLocal(cfgRes.Config, Config);
                Storage.SaveConfig(Config);
            }

            string mergeMsg = await CloudSyncNowAsync(true);
            ApplyThemeFromOutside();
            string display = string.IsNullOrWhiteSpace(Config.CloudUserNickname) ? Config.CloudUserEmail : Config.CloudUserNickname;
            return string.Format("✓ 已登录 {0}；{1}", display, mergeMsg);
        }

        public async Task<string> CloudRefreshBindingStatusAsync()
        {
            string url = EffectiveCloudServerUrl;
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(Config.CloudAuthToken))
            {
                return "";
            }
            WeChatBindingInfo info = await CloudSyncService.FetchAccountInfoAsync(url, Config.CloudAuthToken);
            if (info.Success)
            {
                Config.CloudWeChatBound = info.Bound;
                Config.CloudWeChatNickname = info.Nickname ?? "";
                Storage.SaveConfig(Config);
                return info.Bound ? ("✓ 已绑定微信：" + (string.IsNullOrWhiteSpace(info.Nickname) ? "微信用户" : info.Nickname)) : "当前未绑定微信";
            }
            return info.ErrorMessage ?? "";
        }

        public async Task<string> CloudUnbindWeChatAsync()
        {
            string url = EffectiveCloudServerUrl;
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(Config.CloudAuthToken))
            {
                return "⚠ 请先登录云端账号。";
            }
            WeChatBindingInfo res = await CloudSyncService.UnbindWeChatAsync(url, Config.CloudAuthToken);
            if (!res.Success)
            {
                return "⚠ 解绑失败：" + (res.ErrorMessage ?? "未知错误");
            }
            Config.CloudWeChatBound = false;
            Config.CloudWeChatNickname = "";
            Storage.SaveConfig(Config);
            return "✓ 已解除微信绑定。";
        }

        public void CloudLogout()
        {
            Config.CloudAuthToken = "";
            Config.CloudSyncEnabled = true;
            Config.CloudUserEmail = "";
            Config.CloudUserNickname = "";
            Config.CloudWeChatBound = false;
            Config.CloudWeChatNickname = "";
            Storage.SaveConfig(Config);
        }

        public async Task<string> CloudPullConfigAsync()
        {
            string url = EffectiveCloudServerUrl;
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(Config.CloudAuthToken))
            {
                return "⚠ 请先登录云端账号。";
            }
            CloudConfigResult cfgRes = await CloudSyncService.PullCloudConfigAsync(url, Config.CloudAuthToken);
            if (!cfgRes.Success)
            {
                return "⚠ 拉取配置失败：" + cfgRes.ErrorMessage;
            }
            if (cfgRes.ConfigVersion <= 0)
            {
                return "云端尚未保存过配置，已保留当前本地设置";
            }
            if (cfgRes.Config != null)
            {
                CloudSyncService.ApplyCloudConfigToLocal(cfgRes.Config, Config);
                Storage.SaveConfig(Config);
                ApplyThemeFromOutside();
            }
            return "✓ 已从云端同步 AI 与偏好设置";
        }

        public async Task<string> CloudPushConfigAsync()
        {
            string url = EffectiveCloudServerUrl;
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(Config.CloudAuthToken))
            {
                return "⚠ 请先登录云端账号。";
            }
            return await CloudSyncService.PushCloudConfigAsync(url, Config.CloudAuthToken, Config);
        }

        public async Task<string> CloudSyncNowAsync(bool isManual)
        {
            if (_isCloudSyncInFlight) return "正在同步云端数据...";
            string url = EffectiveCloudServerUrl;
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(Config.CloudAuthToken))
            {
                return "⚠ 未登录云端账号。";
            }

            _isCloudSyncInFlight = true;
            try
            {
                var deletedPayload = new Dictionary<string, object>();
                if (_deletedTaskIds.Count > 0) deletedPayload["Tasks"] = new Dictionary<string, long>(_deletedTaskIds);
                if (_deletedNoteIds.Count > 0) deletedPayload["StickyNotes"] = new Dictionary<string, long>(_deletedNoteIds);
                if (_deletedParcelIds.Count > 0) deletedPayload["Parcels"] = new Dictionary<string, long>(_deletedParcelIds);

                var revivedPayload = new Dictionary<string, object>();
                if (_revivedTaskIds.Count > 0) revivedPayload["Tasks"] = _revivedTaskIds.ToList();
                if (_revivedParcelIds.Count > 0) revivedPayload["Parcels"] = _revivedParcelIds.ToList();

                CloudMergeResult merged = await CloudSyncService.MergeDataAsync(
                    url,
                    Config.CloudAuthToken,
                    Data,
                    Config.CloudSyncVersion,
                    deletedPayload,
                    revivedPayload);

                if (!merged.Success)
                {
                    return "⚠ 云端同步失败：" + merged.ErrorMessage;
                }

                _deletedTaskIds.Clear();
                _deletedNoteIds.Clear();
                _deletedParcelIds.Clear();
                _revivedTaskIds.Clear();
                _revivedParcelIds.Clear();

                if (merged.Data != null)
                {
                    if (merged.Data.Tasks != null) Data.Tasks = merged.Data.Tasks;
                    if (merged.Data.StickyNotes != null && merged.Data.StickyNotes.Count > 0)
                    {
                        Data.StickyNotes = merged.Data.StickyNotes;
                    }
                    if (merged.Data.Parcels != null) Data.Parcels = merged.Data.Parcels;
                    if (merged.Data.Timetable != null) Data.Timetable = merged.Data.Timetable;
                    SaveDataMarkSelf(false);
                }

                Config.CloudServerUrl = url;
                Config.CloudSyncVersion = merged.SyncVersion;
                Config.CloudLastSyncIso = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                Storage.SaveConfig(Config);

                ApplyDisplayModeVisibility();
                RefreshAllViews();
                return "已同步云端数据";
            }
            finally
            {
                _isCloudSyncInFlight = false;
            }
        }

        public async Task<string> CheckForUpdatesAndPromptAsync(bool isManual)
        {
            string url = EffectiveCloudServerUrl;
            if (string.IsNullOrEmpty(url))
            {
                return "⚠ 未配置内置云端服务器地址。";
            }

            UpdateCheckResult res = await CloudSyncService.CheckForUpdateAsync(url, AppMeta.VersionTag);
            if (!res.Success)
            {
                if (isManual)
                {
                    GlassControlStyles.ShowNoticeDialog(_dashboardWindow, "检查软件更新", "检查更新失败：" + res.ErrorMessage, ThemeService.GetPalette(Config.PanelTheme, 0.98), ThemeService.GetScaleMetrics(Config.UiScale, Config.PanelFontSize), true);
                }
                return "⚠ 检查更新失败：" + res.ErrorMessage;
            }

            if (!res.HasUpdate)
            {
                if (isManual)
                {
                    GlassControlStyles.ShowNoticeDialog(
                        _dashboardWindow,
                        "已是最新版本",
                        string.Format("当前版本 {0} 已与服务器最新版本 ({1}) 一致，无需更新。", AppMeta.VersionTag, res.LatestVersion),
                        ThemeService.GetPalette(Config.PanelTheme, 0.98),
                        ThemeService.GetScaleMetrics(Config.UiScale, Config.PanelFontSize),
                        false);
                }
                return string.Format("✓ 当前已是最新版本 ({0})", AppMeta.VersionTag);
            }

            if (!isManual && !res.IsMandatory
                && string.Equals(Config.SkippedUpdateVersion, res.LatestVersion, StringComparison.OrdinalIgnoreCase))
            {
                return "已忽略版本 " + res.LatestVersion;
            }

            Action openPrompt = delegate
            {
                var win = new UpdatePromptWindow(
                    res,
                    Config.PanelTheme,
                    delegate(string skippedVer)
                    {
                        Config.SkippedUpdateVersion = skippedVer;
                        Storage.SaveConfig(Config);
                    },
                    delegate
                    {
                        Shutdown();
                        if (Application.Current != null) Application.Current.Shutdown();
                    });
                win.Show();
            };

            if (Application.Current != null && Application.Current.Dispatcher != null)
            {
                await Application.Current.Dispatcher.InvokeAsync(openPrompt);
            }

            return string.Format("发现新版本 {0}", res.LatestVersion);
        }

        private void ApplyThemeFromOutside()
        {
            if (Application.Current != null && Application.Current.Dispatcher != null)
            {
                Application.Current.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_dashboardWindow != null)
                    {
                        _dashboardWindow.UpdateMisTabVisibility();
                        _dashboardWindow.ApplyThemeAndRefreshAll();
                    }
                    RebuildTrayMenu();
                    RefreshAllViews();
                }));
            }
        }
    }
}
