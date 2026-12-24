using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Chess.Core;

namespace Chess.Presentation
{
    /// <summary>
    /// 메인메뉴 '오늘의 임무' 카드를 임무판으로 바꿈 — [일일][주간][업적][우편] 탭, 항목마다 진행도·보상·[받기].
    /// 씬 작업 없이 MainMenuManager가 카드에 붙여 코드로 채움 (카드 배경·아이콘·제목은 씬 것 그대로 사용).
    /// 진행도·지급은 전부 서버. 서버 데이터가 바뀌면(실시간 리스너) 자동 갱신.
    /// </summary>
    public class MainMissionBoard : MonoBehaviour
    {
        // ── 규격 (카드 950 폭 기준) ──
        public const float CardHeight = 540f;
        const float Pad = 30f, HeaderH = 90f, RowH = 100f, RowGap = 6f;
        const float TabW = 130f, TabH = 56f, TabGap = 8f;

        static readonly Color TabOn      = new Color(0.71f, 0.48f, 1f, 0.95f);
        static readonly Color TabOff     = new Color(1f, 1f, 1f, 0.06f);
        static readonly Color TabTextOn  = new Color(0.08f, 0.05f, 0.14f, 1f);
        static readonly Color TabTextOff = new Color(0.75f, 0.75f, 0.8f, 1f);
        static readonly Color RowBg      = new Color(1f, 1f, 1f, 0.045f);
        static readonly Color BarBg      = new Color(0.245f, 0.245f, 0.245f, 1f);
        static readonly Color BarFill    = new Color(0.71f, 0.48f, 1f, 1f);
        static readonly Color BarDone    = new Color(1f, 0.776f, 0.259f, 1f);   // #ffc642
        static readonly Color ClaimBtn   = new Color(1f, 0.776f, 0.259f, 1f);
        static readonly Color ClaimText  = new Color(0.1f, 0.08f, 0.02f, 1f);
        static readonly Color RewardCol  = new Color(0.85f, 0.8f, 1f, 1f);
        static readonly Color DoneCol    = new Color(0.55f, 0.55f, 0.6f, 1f);
        static readonly Color BadgeCol   = new Color(0.9f, 0.22f, 0.22f, 1f);
        static readonly Color SubCol     = new Color(0.7f, 0.7f, 0.75f, 1f);

        enum Tab { Daily, Weekly, Achievement, Mail }
        static readonly string[] TabNames = { "일일", "주간", "업적", "우편" };

        TMP_FontAsset _font;
        Sprite _cardSprite, _barSprite;

        Tab _tab = Tab.Daily;
        readonly Image[] _tabBg = new Image[4];
        readonly TextMeshProUGUI[] _tabText = new TextMeshProUGUI[4];
        readonly GameObject[] _tabBadge = new GameObject[4];
        readonly TextMeshProUGUI[] _tabBadgeText = new TextMeshProUGUI[4];
        RectTransform _content;
        ScrollRect _scroll;

        readonly HashSet<string> _busy = new HashSet<string>();
        List<FirebaseManager.MailItem> _mail;      // null = 아직 안 불러옴
        bool _mailLoading;
        int _lastMailPending = -1;
        bool _cfgLoaded;

        /// <summary>카드에 붙이고 채움. title/icon은 씬의 기존 것, hide는 더 이상 안 쓰는 옛 요소.</summary>
        public void Init(TMP_FontAsset font, Sprite barSprite, TextMeshProUGUI title, RectTransform icon, params GameObject[] hide)
        {
            _font = font;
            _barSprite = barSprite;
            var cardImg = GetComponent<Image>();
            _cardSprite = cardImg != null ? cardImg.sprite : null;

            foreach (var h in hide) if (h != null) h.SetActive(false);

            var rt = (RectTransform)transform;
            rt.sizeDelta = new Vector2(rt.sizeDelta.x, CardHeight);
            float w = rt.sizeDelta.x;

            // 머리줄: 아이콘·제목은 위치만 맞춤
            if (icon != null) icon.anchoredPosition = new Vector2(Pad + 10f, -(HeaderH - icon.sizeDelta.y) * 0.5f);
            if (title != null)
            {
                title.text = "임무";
                var trt = title.rectTransform;
                trt.anchoredPosition = new Vector2(Pad + 70f, -(HeaderH - trt.sizeDelta.y) * 0.5f);
                trt.sizeDelta = new Vector2(220f, trt.sizeDelta.y);
            }

            // 탭 4개 (오른쪽 정렬)
            float x = w - Pad - (TabW * 4 + TabGap * 3);
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var tab = NewRect($"Tab_{TabNames[i]}", transform);
                Place(tab, x + i * (TabW + TabGap), -(HeaderH - TabH) * 0.5f, TabW, TabH);
                _tabBg[i] = AddImage(tab.gameObject, TabOff, _cardSprite);
                _tabBg[i].raycastTarget = true;
                var btn = tab.gameObject.AddComponent<Button>();
                btn.targetGraphic = _tabBg[i];
                btn.onClick.AddListener(() => SelectTab((Tab)idx));
                _tabText[i] = AddText(tab, TabNames[i], 28f, TabTextOff, TextAlignmentOptions.Center);
                Stretch(_tabText[i].rectTransform);

                var badge = NewRect("Badge", tab);
                badge.anchorMin = badge.anchorMax = new Vector2(1f, 1f);
                badge.pivot = new Vector2(0.5f, 0.5f);
                badge.anchoredPosition = new Vector2(-8f, -6f);
                badge.sizeDelta = new Vector2(32f, 32f);
                var bimg = AddImage(badge.gameObject, BadgeCol, _cardSprite);
                bimg.pixelsPerUnitMultiplier = 3f;
                _tabBadgeText[i] = AddText(badge, "", 20f, Color.white, TextAlignmentOptions.Center);
                Stretch(_tabBadgeText[i].rectTransform);
                _tabBadge[i] = badge.gameObject;
                badge.gameObject.SetActive(false);
            }

            // 목록 (스크롤 — 업적·우편이 길 때)
            var view = NewRect("List", transform);
            Place(view, Pad, -HeaderH, w - Pad * 2, CardHeight - HeaderH - 20f);
            view.gameObject.AddComponent<RectMask2D>();
            var hit = AddImage(view.gameObject, new Color(0, 0, 0, 0), null);   // 빈 곳 드래그도 스크롤
            hit.raycastTarget = true;

            _content = NewRect("Content", view);
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot     = new Vector2(0.5f, 1f);
            _content.anchoredPosition = Vector2.zero;
            _content.sizeDelta = Vector2.zero;
            var vlg = _content.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = RowGap;
            vlg.childControlWidth = true;  vlg.childForceExpandWidth = true;
            vlg.childControlHeight = false; vlg.childForceExpandHeight = false;
            var fit = _content.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _scroll = view.gameObject.AddComponent<ScrollRect>();
            _scroll.content = _content;
            _scroll.viewport = view;
            _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 30f;

            if (transform.parent is RectTransform prt) LayoutRebuilder.MarkLayoutForRebuild(prt);

            FirebaseManager.Instance?.SubscribeDataChanged(OnData);
            _cfgLoaded = EconomyConfig.Loaded;
            SelectTab(Tab.Daily);
        }

        void OnDestroy() => FirebaseManager.Instance?.UnsubscribeDataChanged(OnData);

        void Update()
        {
            // 경제 설정(업적 목록 등)이 늦게 도착하면 한 번 다시 그림
            if (_cfgLoaded != EconomyConfig.Loaded) { _cfgLoaded = EconomyConfig.Loaded; Refresh(); }
        }

        void OnData(FirestorePlayerData d)
        {
            if (this == null || _content == null) return;
            if (d != null && d.mailPending != _lastMailPending)
            {
                _lastMailPending = d.mailPending;
                _mail = null;   // 우편 수가 바뀜 → 목록 다시 불러오기
            }
            Refresh();
        }

        void SelectTab(Tab t)
        {
            _tab = t;
            if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;
            Refresh();
        }

        // ─── 그리기 ─────────────────────────────────────────────────

        void Refresh()
        {
            if (_content == null) return;
            RefreshTabs();

            for (int i = _content.childCount - 1; i >= 0; i--)
            {
                var c = _content.GetChild(i).gameObject;
                c.SetActive(false);
                Destroy(c);
            }

            if (FirebaseManager.Instance?.CachedData == null)
            {
                AddMessageRow("서버에 연결되지 않았습니다.");
                return;
            }

            if (_tab == Tab.Mail) { DrawMail(); return; }

            var p = (DailySystem.Period)(int)_tab;
            var list = DailySystem.List(p);
            if (list.Count == 0) { AddMessageRow("불러오는 중..."); return; }

            // 받을 수 있는 것 → 진행 중 → 받은 것 순
            var order = new List<EconomyConfig.Mission>(list);
            order.Sort((a, b) => Rank(p, a).CompareTo(Rank(p, b)));
            foreach (var m in order) AddMissionRow(p, m);
        }

        static int Rank(DailySystem.Period p, EconomyConfig.Mission m)
            => DailySystem.CanClaim(p, m) ? 0 : DailySystem.IsClaimed(p, m) ? 2 : 1;

        void RefreshTabs()
        {
            for (int i = 0; i < 4; i++)
            {
                bool on = (int)_tab == i;
                _tabBg[i].color   = on ? TabOn : TabOff;
                _tabText[i].color = on ? TabTextOn : TabTextOff;
                int n = i < 3 ? DailySystem.ClaimableCount((DailySystem.Period)i) : DailySystem.MailPending;
                _tabBadge[i].SetActive(n > 0);
                _tabBadgeText[i].text = n > 9 ? "9+" : n.ToString();
            }
        }

        void AddMissionRow(DailySystem.Period p, EconomyConfig.Mission m)
        {
            var row = NewRow();
            float w = ((RectTransform)_content.parent).rect.width;

            int prog = Mathf.Min(DailySystem.Progress(p, m), m.target);
            bool claimed = DailySystem.IsClaimed(p, m);
            bool can = DailySystem.CanClaim(p, m);

            var name = AddText(row, DailySystem.DisplayName(p, m), 30f, claimed ? DoneCol : Color.white, TextAlignmentOptions.MidlineLeft);
            Place(name.rectTransform, 24f, -12f, w - 300f, 44f);

            float barW = w - 420f;
            var bar = NewRect("Bar", row);
            Place(bar, 24f, -66f, barW, 14f);
            AddImage(bar.gameObject, BarBg, _barSprite);
            var fill = NewRect("Fill", bar);
            Stretch(fill);
            var fimg = AddImage(fill.gameObject, prog >= m.target ? BarDone : BarFill, _barSprite);
            fimg.type = Image.Type.Filled;
            fimg.fillMethod = Image.FillMethod.Horizontal;
            fimg.fillAmount = m.target > 0 ? (float)prog / m.target : 0f;

            var cnt = AddText(row, $"{prog:N0} / {m.target:N0}", 24f, SubCol, TextAlignmentOptions.MidlineLeft);
            Place(cnt.rectTransform, 24f + barW + 14f, -54f, 140f, 36f);

            string reward = DailySystem.RewardText(m.gems, m.currency);
            if (can)
            {
                string key = $"{p}/{m.id}";
                AddClaimButton(row, w, $"받기  {reward}", _busy.Contains(key), () => Claim(p, m, key));
            }
            else
            {
                var r = AddText(row, claimed ? "완료" : reward, 26f, claimed ? DoneCol : RewardCol, TextAlignmentOptions.MidlineRight);
                Place(r.rectTransform, w - 24f - 220f, -(RowH - 50f) * 0.5f, 220f, 50f);
            }
        }

        async void Claim(DailySystem.Period p, EconomyConfig.Mission m, string key)
        {
            if (DailySystem.Instance == null || !_busy.Add(key)) return;
            Refresh();
            var r = await DailySystem.Instance.ClaimAsync(p, m);
            _busy.Remove(key);
            if (this == null) return;
            Toast.Show(r.ok ? $"{DailySystem.DisplayName(p, m)}  {DailySystem.GrantedText(r)}"
                            : (string.IsNullOrEmpty(r.error) ? "보상을 받지 못했습니다." : r.error));
            Refresh();   // 실제 반영은 서버 데이터 갱신 때 다시 그림
        }

        // ─── 우편 ───────────────────────────────────────────────────

        void DrawMail()
        {
            if (_mail == null)
            {
                AddMessageRow("불러오는 중...");
                if (!_mailLoading) LoadMail();
                return;
            }
            if (_mail.Count == 0) { AddMessageRow("받은 우편이 없습니다.\n시즌·승급 보상이 우편으로 도착합니다."); return; }

            float w = ((RectTransform)_content.parent).rect.width;
            if (_mail.Count >= 2)
            {
                var all = NewRow(70f);
                int g = 0, c = 0;
                foreach (var m in _mail) { g += m.gems; c += m.currency; }
                var t = AddText(all, $"우편 {_mail.Count}통  {DailySystem.RewardText(g, c)}", 26f, SubCol, TextAlignmentOptions.MidlineLeft);
                Place(t.rectTransform, 24f, -10f, w - 300f, 50f);
                AddClaimButton(all, w, "모두 받기", _busy.Contains("mail/*"), () => ClaimMail(null), 70f);
            }
            foreach (var m in _mail) AddMailRow(m, w);
        }

        void AddMailRow(FirebaseManager.MailItem m, float w)
        {
            var row = NewRow();
            var title = AddText(row, string.IsNullOrEmpty(m.title) ? "우편" : m.title, 30f, Color.white, TextAlignmentOptions.MidlineLeft);
            Place(title.rectTransform, 24f, -10f, w - 300f, 44f);

            string sub = m.body ?? "";
            if (m.expiresAt != default)
            {
                int days = Mathf.Max(0, Mathf.CeilToInt((float)(m.expiresAt - System.DateTime.UtcNow).TotalDays));
                sub = (sub.Length > 0 ? sub + "  ·  " : "") + $"{days}일 남음";
            }
            var s = AddText(row, sub, 22f, SubCol, TextAlignmentOptions.MidlineLeft);
            s.overflowMode = TextOverflowModes.Ellipsis;
            Place(s.rectTransform, 24f, -56f, w - 300f, 32f);

            AddClaimButton(row, w, $"받기  {DailySystem.RewardText(m.gems, m.currency)}", _busy.Contains("mail/" + m.id), () => ClaimMail(m.id));
        }

        async void LoadMail()
        {
            if (FirebaseManager.Instance == null) return;
            _mailLoading = true;
            var list = await FirebaseManager.Instance.GetUnclaimedMailAsync();
            _mailLoading = false;
            if (this == null) return;
            _mail = list ?? new List<FirebaseManager.MailItem>();
            if (_tab == Tab.Mail) Refresh();
        }

        async void ClaimMail(string mailId)
        {
            string key = "mail/" + (mailId ?? "*");
            if (DailySystem.Instance == null || !_busy.Add(key)) return;
            Refresh();
            var r = await DailySystem.Instance.ClaimMailAsync(mailId);
            _busy.Remove(key);
            if (this == null) return;
            if (r.ok)
            {
                string got = DailySystem.GrantedText(r);
                Toast.Show(string.IsNullOrEmpty(got) ? "우편을 받았습니다." : $"우편 수령  {got}");
            }
            else Toast.Show(string.IsNullOrEmpty(r.error) ? "우편을 받지 못했습니다." : r.error);
            _mail = null;   // 다시 불러옴
            Refresh();
        }

        // ─── 공용 조각 ──────────────────────────────────────────────

        RectTransform NewRow(float h = RowH)
        {
            var row = NewRect("Row", _content);
            row.sizeDelta = new Vector2(0f, h);
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = h; le.minHeight = h;
            AddImage(row.gameObject, RowBg, _cardSprite);
            return row;
        }

        void AddMessageRow(string msg)
        {
            var row = NewRow(140f);
            var t = AddText(row, msg, 26f, SubCol, TextAlignmentOptions.Center);
            t.textWrappingMode = TextWrappingModes.Normal;
            Stretch(t.rectTransform);
        }

        void AddClaimButton(RectTransform row, float rowW, string label, bool busy, UnityEngine.Events.UnityAction onClick, float rowH = RowH)
        {
            const float bw = 230f, bh = 60f;
            var b = NewRect("Claim", row);
            Place(b, rowW - 20f - bw, -(rowH - bh) * 0.5f, bw, bh);
            var img = AddImage(b.gameObject, ClaimBtn, _cardSprite);
            img.raycastTarget = true;
            var btn = b.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.interactable = !busy;
            var cb = btn.colors; cb.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.8f); btn.colors = cb;
            btn.onClick.AddListener(onClick);
            var t = AddText(b, busy ? "받는 중..." : label, 24f, ClaimText, TextAlignmentOptions.Center);
            t.fontStyle = FontStyles.Bold;
            Stretch(t.rectTransform);
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>왼쪽 위 기준 배치 (x 오른쪽+, y 아래로 음수)</summary>
        static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        static Image AddImage(GameObject go, Color c, Sprite sprite)
        {
            var img = go.AddComponent<Image>();
            img.color = c;
            img.raycastTarget = false;
            if (sprite != null) { img.sprite = sprite; img.type = Image.Type.Sliced; }
            return img;
        }

        TextMeshProUGUI AddText(Transform parent, string text, float size, Color color, TextAlignmentOptions align)
        {
            var rt = NewRect("Text", parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (_font != null) t.font = _font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }
    }
}
