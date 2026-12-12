#nullable disable
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.UI
{
    internal static class EwGuiStyles
    {
        private static bool _initialized;

        internal static Texture2D TexPanelBg;
        internal static Texture2D TexHeaderBg;
        internal static Texture2D TexBorder;
        internal static Texture2D TexBtnNormal;
        internal static Texture2D TexBtnHover;
        internal static Texture2D TexAmberFill;
        internal static Texture2D TexAmberDark;

        internal static GUIStyle BoxPanel;
        internal static GUIStyle LabelHeader;
        internal static GUIStyle LabelText;
        internal static GUIStyle LabelMuted;
        internal static GUIStyle LabelAmber;
        internal static GUIStyle BtnNormal;
        internal static GUIStyle BtnActiveAmber;
        internal static GUIStyle BtnMuted;

        internal static void EnsureInitialized()
        {
            if (_initialized)
                return;

            _initialized = true;

            TexPanelBg = MakeTex(new Color32(38, 40, 43, 242));   // #26282b
            TexHeaderBg = MakeTex(new Color32(20, 21, 23, 250));  // #141517
            TexBorder = MakeTex(new Color32(62, 66, 73, 255));    // #3e4249
            TexBtnNormal = MakeTex(new Color32(27, 29, 32, 255)); // #1b1d20
            TexBtnHover = MakeTex(new Color32(47, 51, 57, 255));  // #2f3339
            TexAmberFill = MakeTex(new Color32(216, 166, 77, 255)); // #d8a64d
            TexAmberDark = MakeTex(new Color32(166, 124, 52, 255));

            BoxPanel = new GUIStyle(GUI.skin.box)
            {
                normal = { background = TexPanelBg, textColor = Color.white },
                padding = new RectOffset(8, 8, 6, 6),
                margin = new RectOffset(0, 0, 0, 0)
            };

            LabelHeader = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color32(232, 234, 237, 255) },
                alignment = TextAnchor.MiddleLeft
            };

            LabelText = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                normal = { textColor = new Color32(215, 218, 222, 255) },
                alignment = TextAnchor.MiddleLeft
            };

            LabelMuted = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                normal = { textColor = new Color32(138, 143, 152, 255) },
                alignment = TextAnchor.MiddleLeft
            };

            LabelAmber = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color32(216, 166, 77, 255) },
                alignment = TextAnchor.MiddleLeft
            };

            BtnNormal = new GUIStyle(GUI.skin.button)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(4, 4, 2, 2),
                normal = { background = TexBtnNormal, textColor = new Color32(215, 218, 222, 255) },
                hover = { background = TexBtnHover, textColor = Color.white },
                active = { background = TexBtnHover, textColor = Color.white }
            };

            BtnActiveAmber = new GUIStyle(BtnNormal)
            {
                normal = { background = TexAmberFill, textColor = new Color32(20, 21, 23, 255) },
                hover = { background = TexAmberFill, textColor = Color.black },
                active = { background = TexAmberDark, textColor = Color.black }
            };

            BtnMuted = new GUIStyle(BtnNormal)
            {
                normal = { background = TexHeaderBg, textColor = new Color32(138, 143, 152, 255) },
                hover = { background = TexBtnNormal, textColor = new Color32(180, 185, 192, 255) }
            };
        }

        internal static bool ShouldHideGui(bool respectHudHidden, out bool leftMission)
        {
            if (Globals._mainGameViewModel == null || !Singleton<ObjectsManager>.InstanceExists() || Singleton<ObjectsManager>.Instance == null)
            {
                leftMission = true;
                return true;
            }

            leftMission = false;

            if (Singleton<InputHandler>.InstanceExists() && Singleton<InputHandler>.Instance.menuOpen)
                return true;

            if (respectHudHidden && !Globals._mainGameViewModel.IsHudVisible)
                return true;

            return false;
        }

        internal static void DrawBorder(Rect r, float thickness = 1f)
        {
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, thickness), TexBorder);
            GUI.DrawTexture(new Rect(r.x, r.yMax - thickness, r.width, thickness), TexBorder);
            GUI.DrawTexture(new Rect(r.x, r.y, thickness, r.height), TexBorder);
            GUI.DrawTexture(new Rect(r.xMax - thickness, r.y, thickness, r.height), TexBorder);
        }

        private static Texture2D MakeTex(Color32 col)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixel(0, 0, col);
            tex.Apply();
            return tex;
        }
    }
}
