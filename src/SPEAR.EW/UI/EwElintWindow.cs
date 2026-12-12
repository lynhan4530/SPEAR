#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using SeaPower;
using UnityEngine;
using Report = DynamicEwMod.State.EwPassiveIntercepts.Contact;

namespace DynamicEwMod.UI
{
    internal sealed class EwElintWindow : MonoBehaviour
    {
        private const int WindowId = 8946;
        private static ObjectBase _unit;
        private static bool _open;
        private Rect _rect = new Rect(80, 110, 762, 336);
        internal Ew3DProfileWindow ProfileWindow;
        private static readonly Vector2 DefaultSize = new Vector2(762, 336);
        private Vector2 _preferredSize = DefaultSize;
        private Vector2 _dragOffset;
        private int _resizeControl;
        private Vector2 _scroll;
        private readonly List<(Report Contact, bool Live)> _reports = new(64);
        private readonly List<string[]> _rows = new(64);
        private static readonly int[] Columns = { 12, 182, 260, 330, 429, 514, 618 };
        private static readonly string[] Header = { "Emitter", "ID", "Bearing", "Band", "State", "Strength", "Position" };
        private string _title, _summary;
        private ObjectBase _last;
        private double _next;
        private bool _alertsOnly;

        internal static void Toggle(ObjectBase unit)
        {
            _open = !_open || _unit != unit;
            _unit = _open ? unit : null;
        }

        private static bool Alert(string state) => state == "LOCK" || state == "LAUNCH";

        internal static string Summary(ObjectBase unit, ReceiverTier tier, float reception, List<(Report Contact, bool Live)> reports)
        {
            int count = 0, locks = 0, launches = 0;
            foreach (var report in reports)
            {
                if (!report.Live) continue;
                count++;
                if (report.Contact.State == "LOCK") locks++;
                if (report.Contact.State == "LAUNCH") launches++;
            }
            // Native alerts can exist without an associated emitter. Never invent a source.
            string warning = launches == 0 && unit.ThreateningMissile != null ? " · Native warning" : "";
            string label = tier == ReceiverTier.EarlyDigital ? "Early digital" : tier.ToString();
            return $"{label} · Look-through {reception:0%} · {count} live · {locks} LOCK · {launches} LAUNCH{warning}";
        }

        private void Refresh()
        {
            _rows.Clear();
            _title = "ELINT   /   " + _unit.DisplayNameShort;
            if (!EwPassiveIntercepts.HasReceiver(_unit, out var tier, out float reception))
            {
                _summary = "No receiver";
                return;
            }
            bool active = EwPassiveIntercepts.GetForUnit(_unit, _reports);
            _summary = active ? Summary(_unit, tier, reception, _reports) : "Receiver inactive";
            _reports.Sort(static (a, b) =>
            {
                int rank = Alert(b.Contact.State).CompareTo(Alert(a.Contact.State));
                return rank != 0 ? rank : a.Contact.Bearing.CompareTo(b.Contact.Bearing);
            });
            foreach (var report in _reports)
            {
                Report c = report.Contact;
                if (!report.Live || (_alertsOnly && !Alert(c.State))) continue;
                bool fix = !c.WarningOnly && EwTriangulationManager.HasFix(_unit, c.Emitter?._baseObject);
                double relative = c.Signal / Math.Max(1e-30, Globals.RcsValues._minDetectableReturnPowerESM);
                _rows.Add(new[] {
                    c.Label, c.WarningOnly ? "RWR" : c.Classified ? "Known" : $"{(int)(100 * c.Progress)}%",
                    $"{(int)Math.Round(c.Bearing) % 360:000}°",
                    c.Band == Globals.Frequency.Undefined ? "—" : c.Band.ToString().Replace("_", " "),
                    c.State, c.Signal <= 0 ? "—" : relative >= 100 ? "Strong" : relative >= 10 ? "Medium" : "Weak",
                    fix ? "Shared fix" : "Bearing only"
                });
            }
        }

        private void OnDestroy() { _unit = null; _open = false; }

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
                ReleaseResize();
                if (_last != null)
                {
                    _last = null;
                    _rows.Clear();
                    _reports.Clear();
                }
                return;
            }
            bool hidden = EwGuiStyles.ShouldHideGui(true, out bool left);
            if (left || !EwConfig.EnableMod || _unit == null || _unit.IsDestroyed || !_unit.IsPlayerObject)
            {
                ReleaseResize();
                _open = false;
                _unit = _last = null;
                _reports.Clear();
                _rows.Clear();
                return;
            }
            if (hidden) { ReleaseResize(); return; }
            var selected = Globals._mainGameViewModel?.SelectedObject?.Value;
            var current = (selected as ObjectBase) ?? (selected as Vehicle)?.Object;
            if (current != null && current.IsPlayerObject && !current.IsDestroyed) _unit = current;
            EwGuiStyles.EnsureInitialized();
            double now = Time.unscaledTimeAsDouble;
            if (_last != _unit || now >= _next || now < _next - .4)
            {
                if (_last != _unit) _scroll = Vector2.zero;
                _last = _unit;
                _next = now + .35;
                Refresh();
            }
            _rect = GUI.Window(WindowId, _rect, Draw, "", GUIStyle.none);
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
            GUI.Label(new Rect(12, 3, _rect.width - 166, 23), _title, EwGuiStyles.LabelHeader);
            if (GUI.Button(new Rect(_rect.width - 148, 4, 108, 22), _alertsOnly ? "Show all" : "Warnings only", EwGuiStyles.BtnNormal))
            {
                _alertsOnly = !_alertsOnly;
                _scroll = Vector2.zero;
                _next = 0;
            }
            if (GUI.Button(new Rect(_rect.width - 32, 4, 24, 22), "×", EwGuiStyles.BtnNormal)) Toggle(_unit);
            GUI.Label(new Rect(12, 32, _rect.width - 20, 22), _summary, EwGuiStyles.LabelText);
            float width = Mathf.Max(734, _rect.width - 28);
            Rect body = new Rect(2, 80, _rect.width - 4, _rect.height - 104);
            _scroll = GUI.BeginScrollView(body, _scroll, new Rect(0, 0, width, Math.Max(24, _rows.Count * 24)));
            if (_rows.Count == 0)
                GUI.Label(new Rect(12, 0, 480, 22), _alertsOnly ? "No emitter-linked warnings" : "No live reports", EwGuiStyles.LabelMuted);
            for (int i = 0; i < _rows.Count; i++)
                Row(_rows[i], i * 24, width, Alert(_rows[i][4]) ? EwGuiStyles.LabelAmber : EwGuiStyles.LabelText);
            GUI.EndScrollView();

            // Pin the header vertically and follow horizontal scrolling on narrow windows.
            GUI.BeginGroup(new Rect(body.x, 56, body.width, 22));
            GUI.DrawTexture(new Rect(0, 0, body.width, 22), EwGuiStyles.TexHeaderBg);
            GUI.BeginGroup(new Rect(-_scroll.x, 0, width, 22));
            Row(Header, 0, width, EwGuiStyles.LabelText);
            GUI.EndGroup();
            GUI.EndGroup();
            GUI.Label(new Rect(12, _rect.height - 23, _rect.width - 42, 21),
                "Drag corner to resize · Double-click corner to reset", EwGuiStyles.LabelMuted);
            ResizeGrip(gripControl);
            GUI.DragWindow(new Rect(0, 0, _rect.width - 155, 30));
        }
    }
}
