#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;
using Report = DynamicEwMod.State.EwPassiveIntercepts.Contact;
using Record = DynamicEwMod.State.ElintJournalStore.Record;

namespace DynamicEwMod.UI
{
    internal sealed class EwElintWindow : MonoBehaviour
    {
        private const int WindowId = OverlayWindowIds.EwElint;
        private static ObjectBase _unit;
        private static bool _open;
        private static int _bringToFrontFrames;
        private Rect _rect = new Rect(80, 110, 762, 336);
        internal Ew3DProfileWindow ProfileWindow;
        private static readonly Vector2 DefaultSize = new Vector2(762, 336);
        private Vector2 _preferredSize = DefaultSize;
        private Vector2 _dragOffset;
        private int _resizeControl;
        private Vector2 _scroll;
        private readonly List<(Report Contact, bool Live)> _reports = new(64);
        private readonly List<RadarWarningSnapshot> _radarWarnings = new(32);
        private readonly List<TracklessWarningSnapshot> _trackless = new(16);
        private readonly List<string[]> _rows = new(64);
        private static readonly int[] Columns = { 12, 182, 260, 330, 429, 514, 618 };
        private static readonly string[] Header = { "Emitter", "ID", "Bearing", "Band", "State", "Strength", "Position" };
        private string _title, _summary;
        private ObjectBase _last;
        private double _next;
        private bool _alertsOnly;
        private JournalView _view = JournalView.Live;
        private ElintJournalStore _journal;
        private readonly List<Record> _history = new(ElintJournalStore.Capacity);
        private readonly List<(int Key, bool Silent, string Status)> _rowInfo = new(64);
        private int _selectedKey;
        private Vector2 _detailsScroll;
        private string _first, _lastHeard, _reporter, _platform;
        private readonly string[] _timeline = new string[ElintJournalStore.TimelineLimit];
        private int _eventCount;

        internal static void Toggle(ObjectBase unit)
        {
            _open = !_open || _unit != unit;
            _unit = _open ? unit : null;
            if (_open)
                _bringToFrontFrames = 2;
            else
                SpearOverlayUi.UnregisterWindow(WindowId);
        }

        private static bool Alert(string state) => ElintJournalStore.Alert(state);

        internal static string Summary(ObjectBase unit, ReceiverTier tier, float reception, List<(Report Contact, bool Live)> reports,
            int extraPitbulls = 0, int extraMaws = 0, int extraRadars = 0, int extraLocks = 0, int extraLaunches = 0)
        {
            int count = extraPitbulls + extraMaws + extraRadars, locks = extraLocks, launches = extraLaunches, pitbulls = extraPitbulls, maws = extraMaws;
            foreach (var report in reports)
            {
                if (!report.Live) continue;
                count++;
                if (report.Contact.State == "LOCK") locks++;
                if (report.Contact.State == "LAUNCH") launches++;
                if (report.Contact.State == "PITBULL") pitbulls++;
                if (report.Contact.State == "MAWS") maws++;
            }
            bool hasTrackless = pitbulls > 0 || maws > 0 || EwWarningManager.HasLiveTracklessWarnings(unit);
            string extra = "";
            if (pitbulls > 0) extra += $" · {pitbulls} PITBULL";
            if (maws > 0) extra += $" · {maws} MAWS";
            // Suppress misleading "Native warning" once EwWarningManager owns live trackless rows.
            string warning = launches == 0 && !hasTrackless && unit.ThreateningMissile != null ? " · Native warning" : "";
            string label = tier == ReceiverTier.EarlyDigital ? "Early digital" : tier.ToString();
            return $"{label} · Look-through {reception:0%} · {count} live · {locks} LOCK · {launches} LAUNCH{extra}{warning}";
        }

        private static string Clock(double seconds)
        {
            int t = (int)Math.Max(0, seconds);
            return $"{t / 3600:00}:{t / 60 % 60:00}:{t % 60:00}";
        }

        private void AddRow(int key, bool silent, string[] cells)
        {
            string status = null;
            if (_view != JournalView.Live)
            {
                var record = _journal?.Find(key);
                status = silent
                    ? (record != null ? $"Silent · Last heard {Clock(record.LastHeard)} · Last report above" : "Silent")
                    : "Live";
                if (record != null && record.Pinned) status += "   [PIN]";
                if (!string.IsNullOrEmpty(record?.PersonalLabel)) status += "   My label · " + record.PersonalLabel;
            }
            _rowInfo.Add((key, silent, status));
            _rows.Add(cells);
        }

        private void Refresh()
        {
            _rows.Clear();
            _rowInfo.Clear();
            _history.Clear();
            _title = "ELINT   /   " + _unit.DisplayNameShort;
            double now = GameTime.missionElapsedTime;
            _journal = EwPassiveIntercepts.SyncJournal(_unit, now);
            bool receiver = EwPassiveIntercepts.HasReceiver(_unit, out var tier, out float reception);
            bool hasMaws = MawsEquipmentResolver.HasMaws(_unit);
            bool active = receiver && EwPassiveIntercepts.GetForUnit(_unit, _reports);
            if (!receiver) _reports.Clear();

            EwWarningManager.CopyLiveRadarWarnings(_unit, _radarWarnings);
            int extraRadars = 0, extraLocks = 0, extraLaunches = 0;
            for (int i = 0; i < _radarWarnings.Count; i++)
            {
                var rw = _radarWarnings[i];
                if (HasLiveReportForRadar(rw.SourceRadar))
                    continue;
                extraRadars++;
                if (rw.State == WarningThreatState.Lock) extraLocks++;
                else if (rw.State == WarningThreatState.Launch) extraLaunches++;
            }

            EwWarningManager.CopyLiveTracklessWarnings(_unit, _trackless);
            int pitbulls = 0, maws = 0;
            for (int i = 0; i < _trackless.Count; i++)
            {
                if (_trackless[i].State == WarningThreatState.Pitbull) pitbulls++;
                else if (_trackless[i].State == WarningThreatState.MawsPlume) maws++;
            }

            if (!receiver && hasMaws)
            {
                string mawsSummary = maws > 0 ? $"MAWS active · {maws} MAWS" : "MAWS active · No plume";
                _summary = mawsSummary;
            }
            else
            {
                _summary = !receiver ? "No receiver" : active ? Summary(_unit, tier, reception, _reports, pitbulls, maws, extraRadars, extraLocks, extraLaunches) : "Receiver inactive";
            }

            if ((receiver || hasMaws) && _view != JournalView.History) AddLiveRows();
            if (_journal != null && _view != JournalView.Live)
            {
                _journal.Query(JournalView.History, _alertsOnly, _history);
                _history.Sort(static (a, b) => a.Pinned != b.Pinned
                    ? b.Pinned.CompareTo(a.Pinned) : b.LastHeard.CompareTo(a.LastHeard));
                foreach (var record in _history)
                {
                    var c = record.Snapshot;
                    AddRow(c.EmitterKey, true, new[] {
                        c.EmitterLabel, c.Classified ? "Known" : c.WarningOnly ? "RWR" : $"{(int)(100 * c.Progress)}%",
                        $"{c.BearingDeg:000}°", c.BandLabel, c.State, c.StrengthLabel,
                        c.Source == SourceKind.SharedFix ? "Shared fix" : "Bearing only"
                    });
                }
            }
            if (_selectedKey != 0)
            {
                var selected = _journal?.Find(_selectedKey);
                if (selected == null) SelectRow(0);
                else RefreshDetails(selected, now);
            }
        }

        private bool HasLiveReportForRadar(SensorSystemRadar radar)
        {
            if (radar == null) return false;
            for (int i = 0; i < _reports.Count; i++)
            {
                if (_reports[i].Live && ReferenceEquals(_reports[i].Contact.Emitter, radar))
                    return true;
            }
            return false;
        }

        private void AddLiveRows()
        {
            _reports.Sort(static (a, b) =>
            {
                int rank = Alert(b.Contact.State).CompareTo(Alert(a.Contact.State));
                return rank != 0 ? rank : a.Contact.Bearing.CompareTo(b.Contact.Bearing);
            });
            foreach (var report in _reports)
            {
                Report c = report.Contact;
                if (!report.Live || (_alertsOnly && !Alert(c.State))) continue;
                bool fix = !c.WarningOnly && EwTriangulationManager.HasFix(_unit, c.Host);
                string bearingText = $"{(int)Math.Round(c.Bearing) % 360:000}°";
                if (c.WarningOnly && c.Emitter is SensorSystemRadar wr &&
                    EwWarningManager.TryGetRadarWarning(_unit, wr, out float qBrg, out float qRes, out _))
                {
                    bearingText = WarningPhysicsMath.FormatSectorBearing(qBrg, qRes);
                }
                AddRow(c.EmitterKey, false, new[] {
                    c.Label, c.WarningOnly ? "RWR" : c.Classified ? "Known" : $"{(int)(100 * c.Progress)}%",
                    bearingText,
                    EwElintJournal.Band(c.Band), c.State, EwElintJournal.Strength(c.Signal),
                    fix ? "Shared fix" : "Bearing only"
                });
            }

            // Show live RWR/normalized radar warnings not already reported by passive ESM (e.g. S-Band SPY-1A on SPO-15/AircraftRWR).
            for (int i = 0; i < _radarWarnings.Count; i++)
            {
                var rw = _radarWarnings[i];
                if (HasLiveReportForRadar(rw.SourceRadar))
                    continue;
                string stateLabel = WarningPhysicsMath.StateLabel(rw.State);
                if (_alertsOnly && !Alert(stateLabel)) continue;
                int key = EwElintJournal.ObserveWarningRadar(_unit, in rw, GameTime.missionElapsedTime);
                string strengthLabel = rw.Strength >= 0.66f ? "Strong" : rw.Strength >= 0.33f ? "Medium" : "Weak";
                AddRow(key, false, new[] {
                    "Unknown radar", "RWR",
                    WarningPhysicsMath.FormatSectorBearing(rw.TrueDisplayBearingDeg, rw.AngularResolutionDeg),
                    EwElintJournal.Band(rw.Band), stateLabel, strengthLabel,
                    "Bearing only"
                });
            }

            for (int i = 0; i < _trackless.Count; i++)
            {
                var w = _trackless[i];
                string stateLabel = WarningPhysicsMath.StateLabel(w.State);
                if (_alertsOnly && !Alert(stateLabel)) continue;
                int key = EwElintJournal.GetOrAllocateTracklessKey(w.SourceObject);
                string emitterName = w.SourceKind == WarningSourceKind.ActiveSeeker ? "Unknown seeker" : "IR/UV plume";
                string idLabel = w.SourceKind == WarningSourceKind.ActiveSeeker ? "RWR" : "MAWS";
                string bandLabel = w.SourceKind == WarningSourceKind.MawsPlume ? "IR/UV" : EwElintJournal.Band(w.Band);
                string strengthLabel = w.Strength >= 0.66f ? "Strong" : w.Strength >= 0.33f ? "Medium" : "Weak";
                AddRow(key, false, new[] {
                    emitterName, idLabel,
                    WarningPhysicsMath.FormatSectorBearing(w.TrueDisplayBearingDeg, w.HalfErrorDeg * 2f),
                    bandLabel, stateLabel, strengthLabel,
                    "Bearing only"
                });
            }
        }

        private void SelectRow(int key)
        {
            var record = key == 0 ? null : _journal?.Find(key);
            _selectedKey = record != null ? key : 0;
            _detailsScroll = Vector2.zero;
            _next = 0;
            if (record != null) RefreshDetails(record, GameTime.missionElapsedTime);
        }

        private void RefreshDetails(Record record, double now)
        {
            var c = record.Snapshot;
            string source = c.Source == SourceKind.SharedFix ? "Shared fix" : "Local";
            _first = $"First heard {Clock(record.FirstHeard)}  ·  {(_journal.IsLive(record) ? "Live" : "Silent")}";
            _lastHeard = $"Last heard {Clock(record.LastHeard)}  ·  {Clock(now - record.LastHeard)} ago";
            _reporter = $"Reporter  {c.ReporterName}  ·  {source}";
            _platform = "Platform  " + (c.PlatformLabel ?? "Unknown");
            _eventCount = record.EventCount;
            for (int i = 0; i < _eventCount; i++)
            {
                var e = record.EventAt(_eventCount - 1 - i);
                string label = e.Kind switch
                {
                    JournalEvent.StateChanged => e.State,
                    JournalEvent.SharedFix => "Shared fix",
                    JournalEvent.Detected => "Detected · " + e.State,
                    JournalEvent.Reacquired => "Reacquired · " + e.State,
                    _ => "Classified"
                };
                _timeline[i] = $"{Clock(e.Time)}  {label}";
            }
        }

        private void ClearSelection(bool resetView = true)
        {
            _journal = null;
            _selectedKey = 0;
            _scroll = Vector2.zero;
            _rows.Clear();
            _rowInfo.Clear();
            _history.Clear();
            _reports.Clear();
            _radarWarnings.Clear();
            _trackless.Clear();
            if (resetView) _view = JournalView.Live;
        }

        private void OnDisable() { SpearOverlayUi.UnregisterWindow(WindowId); }

        private void OnDestroy() { SpearOverlayUi.UnregisterWindow(WindowId); _unit = null; _open = false; }

        private void ReleaseResize()
        {
            if (_resizeControl != 0 && GUIUtility.hotControl == _resizeControl)
                GUIUtility.hotControl = 0;
            _resizeControl = 0;
        }

        private void ResizeGrip(int control)
        {
            Rect grip = new Rect(_rect.width - 22, _rect.height - 22, 22, 22);
            Event ev = Event.current;
            bool hover = grip.Contains(ev.mousePosition);
            if (ev.type == EventType.MouseDown && ev.button == 0 && hover && GUIUtility.hotControl == 0)
            {
                if (ev.clickCount == 2)
                    _preferredSize = DefaultSize;
                else
                {
                    _resizeControl = GUIUtility.hotControl = control;
                    _dragOffset = _rect.size - ev.mousePosition;
                }
                ev.Use();
            }
            if (_resizeControl != 0 && _resizeControl != control) ReleaseResize();
            if (_resizeControl == control && GUIUtility.hotControl == control)
            {
                if (ev.type == EventType.MouseDrag)
                {
                    Vector2 size = ev.mousePosition + _dragOffset;
                    _preferredSize.x = Mathf.Clamp(size.x, Mathf.Min(520, Screen.width), Screen.width - _rect.x);
                    _preferredSize.y = Mathf.Clamp(size.y, Mathf.Min(192, Screen.height), Screen.height - _rect.y);
                    ev.Use();
                }
                else if (ev.rawType == EventType.MouseUp || ev.type == EventType.Ignore)
                {
                    ReleaseResize();
                    if (ev.type == EventType.MouseUp) ev.Use();
                }
            }
            if (ev.type != EventType.Repaint) return;
            Texture2D dot = hover || _resizeControl == control ? EwGuiStyles.TexAmberFill : Texture2D.whiteTexture;
            for (int y = 0; y < 3; y++)
                for (int x = 0; x < 3 - y; x++)
                    GUI.DrawTexture(new Rect(grip.xMax - 7 - x * 4, grip.yMax - 7 - y * 4, 2, 2), dot);
        }

        private bool _elintVisible, _profileVisible;
        private int _screenWidth, _screenHeight;

        private void LayoutWindows()
        {
            bool profile = ProfileWindow != null && Ew3DProfileWindow.IsOpen;
            if (!_open && !profile)
            {
                _elintVisible = _profileVisible = false;
                return;
            }
            int width = Screen.width, height = Screen.height;
            bool changed = width != _screenWidth || height != _screenHeight;
            if (_open)
            {
                _rect.width = Math.Min(_preferredSize.x, width);
                _rect.height = Math.Min(_preferredSize.y, height);
                _rect.x = Mathf.Clamp(_rect.x, 0, width - _rect.width);
                _rect.y = Mathf.Clamp(_rect.y, 0, height - _rect.height);
            }
            if (profile)
            {
                Rect other = ProfileWindow.Bounds;
                other.x = Mathf.Clamp(other.x, 0, Math.Max(0, width - other.width));
                other.y = Mathf.Clamp(other.y, 0, Math.Max(0, height - other.height));
                // Only arrange on opening or display changes. Never fight a manual drag.
                if (_open && (changed || !_profileVisible || !_elintVisible) && _rect.Overlaps(other))
                {
                    bool profileFirst = _profileVisible && !_elintVisible;
                    Rect first = profileFirst ? other : _rect;
                    Rect second = profileFirst ? _rect : other;
                    float a = first.x, b = second.x;
                    if (EwWindowLayout.Separate(width, first.width, second.width, ref a, ref b))
                    {
                        first.x = a;
                        second.x = b;
                    }
                    else
                    {
                        a = first.y;
                        b = second.y;
                        if (EwWindowLayout.Separate(height, first.height, second.height, ref a, ref b))
                        {
                            first.y = a;
                            second.y = b;
                        }
                    }
                    _rect = profileFirst ? second : first;
                    other = profileFirst ? first : second;
                }
                ProfileWindow.Bounds = other;
            }
            _screenWidth = width;
            _screenHeight = height;
            _elintVisible = _open;
            _profileVisible = profile;
        }

        private void OnGUI()
        {
            LayoutWindows();
            // Submit both non-modal windows in the same IMGUI event pass.
            if (ProfileWindow != null) ProfileWindow.RenderWindow();
            if (!_open)
            {
                SpearOverlayUi.UnregisterWindow(WindowId);
                ReleaseResize();
                if (_last != null)
                {
                    _last = null;
                    ClearSelection();
                }
                return;
            }
            bool hidden = EwGuiStyles.ShouldHideGui(true, out bool left);
            if (left || !EwConfig.EnableMod || _unit == null || _unit.IsDestroyed || !_unit.IsPlayerObject)
            {
                SpearOverlayUi.UnregisterWindow(WindowId);
                ReleaseResize();
                _open = false;
                _unit = _last = null;
                ClearSelection();
                return;
            }
            if (hidden) { SpearOverlayUi.UnregisterWindow(WindowId); ReleaseResize(); return; }
            var selected = Globals._mainGameViewModel?.SelectedObject?.Value;
            var current = (selected as ObjectBase) ?? (selected as Vehicle)?.Object;
            if (current != null && current.IsPlayerObject && !current.IsDestroyed) _unit = current;
            EwGuiStyles.EnsureInitialized();
            double now = Time.unscaledTimeAsDouble;
            if (_last != _unit || now >= _next || now < _next - .4)
            {
                if (_last != _unit) ClearSelection(resetView: false);
                _last = _unit;
                _next = now + .35;
                Refresh();
            }
            _rect = GUI.Window(WindowId, _rect, Draw, "", GUIStyle.none);
            SpearOverlayUi.ApplyBringToFront(WindowId, ref _bringToFrontFrames);
            SpearOverlayUi.RegisterWindow(WindowId, _rect);
        }

        private static void Row(string[] cells, float y, float width, GUIStyle style)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                int right = i + 1 < cells.Length ? Columns[i + 1] : 732;
                float scale = width / 734f;
                GUI.Label(new Rect(Columns[i] * scale, y, (right - Columns[i]) * scale - 5, 22), cells[i], style);
            }
        }

        private void Tab(float x, JournalView mode, string text)
        {
            if (GUI.Button(new Rect(x, 4, 54, 22), text,
                mode == _view ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnNormal) && mode != _view)
            {
                _view = mode;
                _scroll = Vector2.zero;
                SelectRow(0);
            }
        }

        private void DrawDetails(Record record, float top, float height)
        {
            float w = _rect.width;
            GUI.DrawTexture(new Rect(2, top, w - 4, 26), EwGuiStyles.TexHeaderBg);
            GUI.Label(new Rect(12, top + 2, w - 202, 22), "Timeline & Notes", EwGuiStyles.LabelHeader);
            if (GUI.Button(new Rect(w - 182, top + 2, 62, 22), record.Pinned ? "Unpin" : "Pin",
                record.Pinned ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnNormal))
            {
                record.Pinned = !record.Pinned;
                _next = 0;
            }
            if (GUI.Button(new Rect(w - 114, top + 2, 104, 22), "Close details", EwGuiStyles.BtnNormal))
                SelectRow(0);

            // Keep the heading and close control accessible even at minimum window height.
            float width = w - 32, left = width * .56f;
            _detailsScroll = GUI.BeginScrollView(new Rect(6, top + 26, w - 12, height - 26),
                _detailsScroll, new Rect(0, 0, width, Math.Max(124, _eventCount * 19)));
            GUI.Label(new Rect(6, 0, left - 8, 18), _first, EwGuiStyles.LabelText);
            GUI.Label(new Rect(6, 18, left - 8, 18), _lastHeard, EwGuiStyles.LabelText);
            GUI.Label(new Rect(6, 36, left - 8, 18), _reporter, EwGuiStyles.LabelText);
            GUI.Label(new Rect(6, 54, left - 8, 18), _platform, EwGuiStyles.LabelText);
            GUI.Label(new Rect(6, 74, 88, 22), "Personal label", EwGuiStyles.LabelMuted);
            GUI.Label(new Rect(6, 99, 88, 22), "My note", EwGuiStyles.LabelMuted);
            record.PersonalLabel = GUI.TextField(new Rect(94, 74, left - 100, 22), record.PersonalLabel, ElintJournalStore.LabelLimit);
            record.Note = GUI.TextField(new Rect(94, 99, left - 100, 22), record.Note, ElintJournalStore.NoteLimit);
            for (int i = 0; i < _eventCount; i++)
                GUI.Label(new Rect(left + 4, i * 19, width - left - 4, 19), _timeline[i], EwGuiStyles.LabelText);
            GUI.EndScrollView();
        }

        private void Draw(int id)
        {
            // Reserve the grip before the scroll view, whose control count can change during a drag.
            int gripControl = GUIUtility.GetControlID(0x454C49, FocusType.Passive);
            Rect panel = new Rect(0, 0, _rect.width, _rect.height);
            Color previous = GUI.color;
            GUI.color = new Color32(38, 40, 43, 255);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = previous;
            EwGuiStyles.DrawBorder(panel);
            GUI.DrawTexture(new Rect(0, 0, _rect.width, 30), EwGuiStyles.TexHeaderBg);
            GUI.Label(new Rect(12, 3, _rect.width - 340, 23), _title, EwGuiStyles.LabelHeader);
            Tab(_rect.width - 322, JournalView.Live, "Live");
            Tab(_rect.width - 264, JournalView.History, "History");
            Tab(_rect.width - 206, JournalView.All, "All");
            if (GUI.Button(new Rect(_rect.width - 148, 4, 108, 22), _alertsOnly ? "Show all" : "Warnings only", EwGuiStyles.BtnNormal))
            {
                _alertsOnly = !_alertsOnly;
                _scroll = Vector2.zero;
                SelectRow(0);
            }
            if (GUI.Button(new Rect(_rect.width - 32, 4, 24, 22), "×", EwGuiStyles.BtnNormal)) Toggle(_unit);
            GUI.Label(new Rect(12, 32, _rect.width - 20, 22), _summary, EwGuiStyles.LabelText);
            float width = Mathf.Max(734, _rect.width - 28);
            var selected = _selectedKey == 0 ? null : _journal?.Find(_selectedKey);
            float details = selected == null ? 0 : Mathf.Min(152, _rect.height - 140);
            Rect body = new Rect(2, 80, _rect.width - 4, _rect.height - 104 - details);
            if (selected != null) DrawDetails(selected, body.yMax, details);
            float rowHeight = _view == JournalView.Live ? 24 : 42;
            _scroll = GUI.BeginScrollView(body, _scroll, new Rect(0, 0, width, Math.Max(24, _rows.Count * rowHeight)));
            if (_rows.Count == 0)
                GUI.Label(new Rect(12, 0, 480, 22), _alertsOnly ? "No emitter-linked warnings" :
                    _view == JournalView.Live ? "No live reports" : _view == JournalView.History ? "No silent reports" : "No reports",
                    EwGuiStyles.LabelMuted);
            for (int i = 0; i < _rows.Count; i++)
            {
                var info = _rowInfo[i];
                float y = i * rowHeight;
                var bounds = new Rect(0, y, width, rowHeight);
                if (_selectedKey != 0 && info.Key == _selectedKey) GUI.DrawTexture(bounds, EwGuiStyles.TexBtnHover);
                if (GUI.Button(bounds, "", GUIStyle.none) && _journal?.Find(info.Key) != null)
                    SelectRow(_selectedKey == info.Key ? 0 : info.Key);
                Row(_rows[i], y, width, info.Silent ? EwGuiStyles.LabelMuted :
                    Alert(_rows[i][4]) ? EwGuiStyles.LabelAmber : EwGuiStyles.LabelText);
                if (info.Status != null)
                    GUI.Label(new Rect(12, y + 20, width - 24, 20), info.Status,
                        info.Silent ? EwGuiStyles.LabelMuted : EwGuiStyles.LabelText);
            }
            GUI.EndScrollView();

            // Pin the header vertically and follow horizontal scrolling on narrow windows.
            GUI.BeginGroup(new Rect(body.x, 56, body.width, 22));
            GUI.DrawTexture(new Rect(0, 0, body.width, 22), EwGuiStyles.TexHeaderBg);
            GUI.BeginGroup(new Rect(-_scroll.x, 0, width, 22));
            Row(Header, 0, width, EwGuiStyles.LabelText);
            GUI.EndGroup();
            GUI.EndGroup();
            GUI.Label(new Rect(12, _rect.height - 23, _rect.width - 42, 21),
                "Select a row for details · Drag corner to resize · Double-click corner to reset", EwGuiStyles.LabelMuted);
            ResizeGrip(gripControl);
            GUI.DragWindow(new Rect(0, 0, _rect.width - 326, 30));
        }
    }
}
