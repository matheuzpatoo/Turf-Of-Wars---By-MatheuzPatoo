using System;
using S1API.PhoneApp;
using S1API.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TurfWars
{
    public sealed class CheatsApp : PhoneApp
    {
        protected override string AppName => "MatheuzPatoo_TurfWars_Cheats";
        protected override string AppTitle => "Cheats";
        protected override string IconLabel => "Cheats";
        protected override string IconFileName => "MatheuzPatoo_TurfWars_Cheats.png";
        private static Sprite icon;
        protected override Sprite IconSprite => icon != null ? icon : (icon = CreateIcon());

        protected override void OnCreatedUI(GameObject container)
        {
            var panel = UIFactory.Panel("CheatsPanel", container.transform, new Color(0.09f, 0.11f, 0.15f), null, null, true);
            var title = UIFactory.Text("CheatsTitle", "Cheats", panel.transform, 25, TextAnchor.MiddleCenter, FontStyle.Bold);
            title.color = Color.white;
            Place(title.rectTransform, -16, 40);
            var status = UIFactory.Text("CheatsStatus", "Vá para perto de um território rival para testar a batalha.", panel.transform, 16, TextAnchor.UpperCenter, FontStyle.Normal);
            status.color = Color.white;
            status.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(status.rectTransform, -325, 66);
            AddButton(panel.transform, "09:55", -60, () => status.text = Battles.JumpToTime(955), 0);
            AddButton(panel.transform, "14:55", -60, () => status.text = Battles.JumpToTime(1455), 1);
            AddButton(panel.transform, "20:55", -60, () => status.text = Battles.JumpToTime(2055), 2);
            AddButton(panel.transform, "Testar batalha próxima", -103, () => status.text = Battles.TestNearby());
            AddButton(panel.transform, "Encerrar teste", -146, () => status.text = Battles.ResetTest());
            AddButton(panel.transform, "Atacantes (coord.)", -189, () => status.text = Battles.MarkPosition("atacantes"));
            AddButton(panel.transform, "Defensores (coord.)", -232, () => status.text = Battles.MarkPosition("defensores"));
            AddButton(panel.transform, "Ponto de encontro (coord.)", -275, () => status.text = Battles.MarkPosition("encontro"));
        }
        private static void AddButton(Transform parent, string caption, float top, Action action, int column = -1)
        {
            var panel = UIFactory.Panel(caption, parent, new Color(0.18f, 0.29f, 0.43f), null, null, true);
            var rect = panel.GetComponent<RectTransform>();
            Place(rect, top, 38);
            if (column >= 0)
            {
                rect.anchorMin = new Vector2(column / 3f, 1);
                rect.anchorMax = new Vector2((column + 1) / 3f, 1);
                rect.sizeDelta = new Vector2(-12, 38);
            }
            var label = UIFactory.Text("Label", caption, panel.transform, 17, TextAnchor.MiddleCenter, FontStyle.Bold);
            label.color = Color.white;
            label.raycastTarget = false;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = Vector2.zero;
            label.rectTransform.offsetMax = Vector2.zero;
            var button = panel.AddComponent<Button>();
            button.targetGraphic = panel.GetComponent<Image>();
            button.onClick.AddListener(action);
        }

        private static void Place(RectTransform rect, float top, float height)
        {
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = new Vector2(1, 1);
            rect.pivot = new Vector2(0.5f, 1);
            rect.anchoredPosition = new Vector2(0, top);
            rect.sizeDelta = new Vector2(-32, height);
        }

        private static Sprite CreateIcon()
        {
            const int size = 32;
            var texture = new Texture2D(size, size);
            var background = new Color(0.12f, 0.21f, 0.33f);
            var glyph = new Color(0.91f, 0.94f, 0.98f);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int dx = x - 15, dy = y - 15;
                int squared = dx * dx + dy * dy;
                bool clock = (squared >= 85 && squared <= 119) || (dx >= -1 && dx <= 1 && dy >= 0 && dy <= 7)
                    || (dy >= -1 && dy <= 1 && dx >= 0 && dx <= 5);
                texture.SetPixel(x, y, clock ? glyph : background);
            }
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }
    }
}
