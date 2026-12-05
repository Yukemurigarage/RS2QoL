using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace RS2QoL.Patches
{
    /// <summary>
    /// 戦闘のコマンド窓 (技 / 術の一覧) の右下に出る ▼ (D_btn) を小さくするか消す
    /// ([Display] BattleDownArrowScalePercent、既定 0 = 出さない。出すなら 70 がおすすめ、100 = 本体どおり)。
    ///
    /// 本体の ▼ はスマホ版の「1 行送る」タッチボタンで、一覧が 7 個以上 (MenuMax = 6 を超える) なら一番下まで送っても出たまま
    /// (Battle.DrawCommand の最後の SetVisibleDown)。窓は 6 行固定でスクロールバーも件数も無いので、▼ を消すと
    /// 「6 個ちょうど」と「7 個以上」の見分けが付かなくなる (作者の判断で既定は消す。パッドでは上下で回り込むので困らない)。出す時は、100 以外なら
    /// 「まだ下に行がある時だけ」出す (m_MenuScroll + MenuMax &lt; 件数)。一番下まで送ったら消えるので、続きの有無の印になる。
    ///
    /// 絵は ButtonGlyph の矢印と同じやり方: 同じ大きさの透明な絵の中央に縮めた絵を描いて差し替える (位置と当たり判定は変わらない)。
    /// 見える / 見えないは部品の描画フラグだけを変え、タッチの当たり判定 (InputManager) は触らない。
    /// </summary>
    internal static class BattleDownArrow
    {
        public static ConfigEntry<int> Scale;

        private const string Part = "D_btn";
        private static readonly int[] Steps = { 0, 20, 30, 40, 50, 60, 70, 80, 90, 100 };

        public static void Bind(ConfigFile config)
        {
            Scale = config.Bind("Display", "BattleDownArrowScalePercent", 0,
                new ConfigDescription("戦闘の技 / 術の一覧が 7 個以上ある時に窓の右下に出る ▼ の大きさ (%)。0 = 出さない (既定)、100 = 本体どおり (7 個以上なら出たまま)。出すなら 70 がおすすめ。" +
                    "100 以外の時は、まだ下に行がある時だけ出す (一番下まで送ると消える)。本体には ▼ のほかに続きがあることを示す表示が無いので、0 にすると 6 個ちょうどと 7 個以上の見分けが付かなくなる。" +
                    "位置とマウスの当たり判定は変わらない",
                    new AcceptableValueRange<int>(0, 100)));
            Plugin.Log.LogInfo("[BattleDownArrow] BattleDownArrowScalePercent=" + Scale.Value);
        }

        /// <summary>0 = 出さない、20〜100。</summary>
        public static int Percent
        {
            get
            {
                if (Scale == null) return 100;
                int v = Scale.Value;
                return v <= 0 ? 0 : Mathf.Clamp(v, 20, 100);
            }
        }

        /// <summary>MOD 設定画面用: 0 → 20 → 30 … 100 と回す。</summary>
        public static void Cycle(int dir)
        {
            int cur = Percent, idx = 0;
            for (int i = 0; i < Steps.Length; i++) if (Steps[i] <= cur) idx = i;
            idx = (idx + dir + Steps.Length) % Steps.Length;
            Scale.Value = Steps[idx];
        }

        public static string Label(int v) { return v == 0 ? "出さない" : v == 100 ? "100 % (本体どおり)" : v == 70 ? "70 % (おすすめ)" : v + " %"; }

        // ---- 絵の差し替え ----
        // D_btn の絵は UI のデータが直接読む部品の絵で、SSObject.m_tex_list (パスと絵の組、全 UI 共有) に入っている。
        // m_LoadTextureList (押下用の絵) には無い (MenuButton.LoadPushButtonTexture の対象外)。
        // 共有の絵そのものは触らず、この戦闘 UI のスロットだけを縮めた絵に替える (CSpriteStudioObject.SetTexture)。
        private static CSpriteStudioObject s_ui;      // 差し替えた戦闘 UI (戦闘ごとに作り直される)
        private static int s_pct = -1;                // その時の %
        private static Texture2D s_origTex;           // この UI が元々使っていた絵
        private static string s_origPath;
        private static readonly Dictionary<string, Texture2D> s_small = new Dictionary<string, Texture2D>();
        private static int s_smallPct = -1;
        private static bool s_loggedApplied;

        internal static void ApplyTexture(CSpriteStudioObject ui, int pct)
        {
            if (s_ui == ui && s_pct == pct) return;
            if (s_ui != ui)
            {
                s_ui = ui; s_origTex = null; s_origPath = null;
                List<SSObject.TextureList> all = SSObject.m_tex_list;
                for (int i = 0; all != null && i < all.Count; i++)
                {
                    SSObject.TextureList e = all[i];
                    if (e == null || e.m_path == null || e.m_tex == null) continue;
                    if (System.IO.Path.GetFileNameWithoutExtension(e.m_path) != Part) continue;
                    s_origTex = e.m_tex; s_origPath = e.m_path;
                    break;
                }
            }
            s_pct = pct;
            bool shrink = pct > 0 && pct < 100;
            if (shrink && s_smallPct != pct)
            {
                // 前の % の絵は捨てる (今の UI のスロットはこの後すぐ新しい絵に替わる)
                foreach (KeyValuePair<string, Texture2D> kv in s_small) if (kv.Value != null) Object.Destroy(kv.Value);
                s_small.Clear();
                s_smallPct = pct;
            }
            Texture2D t = s_origTex;
            if (shrink && s_origPath != null)
            {
                Texture2D small = GetSmall(s_origPath, pct, s_origTex);
                if (small != null) t = small;
            }
            if (t != null) ui.SetTexture(Part, t);
            if (!s_loggedApplied)
            {
                s_loggedApplied = true;
                Plugin.Log.LogInfo("[BattleDownArrow] applied: " + pct + "%, path " + (s_origPath ?? "(not found)") + ", slot " + ui.GetTextureID(Part) +
                    ", tex " + (t != null ? t.name + " " + t.width + "x" + t.height : "null"));
            }
        }


        /// <summary>縮めた絵 (同じ大きさの透明な絵の中央)。本体が今使っている絵と大きさが違えば別の絵なので使わない。</summary>
        private static Texture2D GetSmall(string fileName, int pct, Texture2D orig)
        {
            Texture2D t;
            if (s_small.TryGetValue(fileName, out t) && t != null) return t;   // Unity の == null は破棄済みも true
            Texture2D src = ButtonGlyph.LoadOwn(fileName);
            if (src == null) return null;
            Texture2D made = null;
            if (orig != null && (orig.width != src.width || orig.height != src.height))
                Plugin.Log.LogWarning("[BattleDownArrow] size differs: " + fileName + " archive " + src.width + "x" + src.height + ", in use " + orig.width + "x" + orig.height);
            else
            {
                try { made = ButtonGlyph.Shrink(src, pct, System.IO.Path.GetFileNameWithoutExtension(fileName)); }
                catch (System.Exception ex) { Plugin.Log.LogWarning("[BattleDownArrow] shrink failed: " + fileName + ": " + ex.Message); }
            }
            Object.Destroy(src);
            s_small[fileName] = made;
            return made;
        }
    }

    /// <summary>
    /// Battle.DrawCommand は毎フレーム最後に SetVisibleDown で ▼ を出し直すので、その後ろ (Postfix) で絵と表示を決め直す。
    /// 100 % の時は表示に触らない (本体どおり)。
    /// </summary>
    [HarmonyPatch(typeof(Battle), "DrawCommand")]
    internal static class BattleDownArrowDrawPatch
    {
        private static readonly AccessTools.FieldRef<Battle, CSpriteStudioObject> UiBattle =
            AccessTools.FieldRefAccess<Battle, CSpriteStudioObject>("UiBattle");
        private static readonly System.Reflection.FieldInfo s_menuScroll = AccessTools.Field(typeof(Battle), "m_MenuScroll");
        private static readonly System.Reflection.FieldInfo s_menuMax = AccessTools.Field(typeof(Battle), "MenuMax");
        private static bool s_logged;

        private static void Postfix(Battle __instance)
        {
            if (!s_logged) { s_logged = true; Plugin.Log.LogInfo("[BattleDownArrow] patched: Battle.DrawCommand"); }
            if (!TouchButtonsBattleUiPatch.IsUiVisible(__instance)) return;
            CSpriteStudioObject ui = UiBattle(__instance);
            if (ui == null || !ui.IsReady()) return;
            int pct = BattleDownArrow.Percent;
            BattleDownArrow.ApplyTexture(ui, pct);
            if (pct == 100) return;
            bool more = false;
            int[] a3 = __instance.A3;
            if (pct > 0 && a3 != null && a3.Length > 0 && s_menuScroll != null && s_menuMax != null)
            {
                int max = (int)s_menuMax.GetValue(null), scroll = (int)s_menuScroll.GetValue(null);
                more = scroll + max < a3[0];
            }
            ui.SetVisible("D_btn", more);
        }
    }
}
