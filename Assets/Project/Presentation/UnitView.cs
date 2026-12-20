using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using Chess.Core;
using DG.Tweening;

namespace Chess.Presentation
{
    public class UnitView : MonoBehaviour
    {
        public UnitState state;
        public SpriteRenderer spriteRenderer;

        public BuffIconConfig buffIconConfig;

        /// <summary>내 기물 여부 (온라인 Player 2는 owner 1이 아군). Initialize 전에 설정.</summary>
        public bool isAlly = true;

        // 체력바 팀 색 — 아군 초록 / 적 빨강, 배경 검정
        static readonly Color AllyHPColor  = new Color(0.25f, 0.85f, 0.30f);
        static readonly Color EnemyHPColor = new Color(0.90f, 0.20f, 0.20f);
        static readonly Color HPBarBgColor = new Color(0f, 0f, 0f, 0.9f);

        private SpriteRenderer hpBarBg;
        private SpriteRenderer hpBarFill;
        private Color originalColor;
        private Sprite _whiteSprite;
        private List<GameObject> _indicatorObjects = new List<GameObject>();

        // 인디케이터 월드 크기 상수
        const float worldIndicatorGap     = 0.04f;
        const float worldIndicatorSize    = 0.24f;
        const float worldIndicatorSpacing = 0.24f;
        const int   maxIndicators         = 4;

        private void Awake()
        {
            if (spriteRenderer == null)
                spriteRenderer = GetComponentInChildren<SpriteRenderer>();

            originalColor = spriteRenderer.color;
            _whiteSprite = CreateWhiteSprite();
        }

        public void Initialize(UnitState unitState)
        {
            state = unitState;

            if (spriteRenderer != null && state.definition.icon != null)
            {
                spriteRenderer.sprite = state.definition.icon;

                float spriteLocalHeight = state.definition.icon.bounds.size.y;
                float scale = state.definition.displayScale / spriteLocalHeight;
                transform.localScale = new Vector3(scale, scale, 1f);
            }
            else if (state.definition.icon == null)
            {
                Debug.LogWarning($"[UnitView] {state.definition.unitName} 아이콘이 없습니다!");
            }

            originalColor = spriteRenderer.color;
            CreateHPBar();
            UpdateVisuals();
        }

        // ─── 체력바·버프 아이콘 공용 홀더 ───────────────────────────
        // 기물 배율(displayScale)·연출 크기 변화와 무관하게 월드 고정 크기·위치로 그리기 위해
        // 기물 루트의 역배율을 가진 홀더에 붙인다. 홀더 안 좌표 = 월드 단위(칸 1개 = 1).
        const float worldBarWidth  = 0.9f;
        const float worldBarHeight = 0.08f;
        const float worldBarY      = -0.545f;   // 칸 중심 기준 체력바 중심 높이 (모든 기물 공통)
        Transform _overlay;

        void EnsureOverlay()
        {
            if (_overlay != null) return;
            var go = new GameObject("Overlay");
            _overlay = go.transform;
            _overlay.SetParent(transform, false);
            _overlay.localPosition = Vector3.zero;
            SyncOverlayScale();
        }

        void SyncOverlayScale()
        {
            if (_overlay == null) return;
            Vector3 p = transform.localScale;
            _overlay.localScale = new Vector3(1f / Mathf.Max(0.0001f, p.x), 1f / Mathf.Max(0.0001f, p.y), 1f);
        }

        // 시전 빛·사망 연출로 루트 크기가 변해도 체력바는 그대로
        void LateUpdate() => SyncOverlayScale();

        void CreateHPBar()
        {
            if (spriteRenderer.sprite == null) return;
            EnsureOverlay();

            // 배경 바
            GameObject bgObj = new GameObject("HPBar_BG");
            bgObj.transform.SetParent(_overlay, false);
            bgObj.transform.localPosition = new Vector3(0f, worldBarY, 0f);
            bgObj.transform.localScale = new Vector3(worldBarWidth, worldBarHeight, 1f);

            hpBarBg = bgObj.AddComponent<SpriteRenderer>();
            hpBarBg.sprite = _whiteSprite;
            hpBarBg.color = HPBarBgColor;
            hpBarBg.sortingOrder = 5;

            // 채움 바 (좌측 피벗으로 좌→우 감소)
            Sprite whitePivotLeft = CreateWhiteSpritePivotLeft();
            GameObject fillObj = new GameObject("HPBar_Fill");
            fillObj.transform.SetParent(bgObj.transform, false);
            fillObj.transform.localPosition = new Vector3(-0.5f, 0f, 0f);
            fillObj.transform.localScale = Vector3.one;

            hpBarFill = fillObj.AddComponent<SpriteRenderer>();
            hpBarFill.sprite = whitePivotLeft;
            hpBarFill.color = isAlly ? AllyHPColor : EnemyHPColor;
            hpBarFill.sortingOrder = 6;
        }

        Sprite CreateWhiteSprite()
        {
            Texture2D tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
        }

        Sprite CreateWhiteSpritePivotLeft()
        {
            Texture2D tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0f, 0.5f), 1f);
        }

        public void UpdatePosition()
        {
            if (state == null) return;
            transform.position = BoardVisualizer.GridToWorld(state.position);
        }

        public void UpdateVisuals()
        {
            if (state == null) return;

            UpdatePosition();

            if (hpBarFill != null)
            {
                float hpPercent = (float)state.currentHP / state.definition.GetEnhancedHP(state.enhanceLevel);
                hpPercent = Mathf.Clamp01(hpPercent);

                Vector3 s = hpBarFill.transform.localScale;
                hpBarFill.transform.localScale = new Vector3(hpPercent, s.y, s.z);
                hpBarFill.color = isAlly ? AllyHPColor : EnemyHPColor;
            }

            RebuildBuffIndicators();
        }

        void RebuildBuffIndicators()
        {
            foreach (var go in _indicatorObjects)
                if (go != null) Destroy(go);
            _indicatorObjects.Clear();

            if (state == null || spriteRenderer.sprite == null) return;

            // 표시할 항목 수집 (상시 효과 → 버프 → 상태이상 → DOT 순)
            // border: 테두리 색. 상시 효과는 금색 테두리로 턴제 버프와 구분
            var entries = new List<(Sprite sprite, Color color, Color border)>();

            foreach (var stat in AlwaysIconStats)
            {
                int amount = state.GetAlwaysModifierFor(stat);
                if (amount == 0) continue;
                Color color = GetIndicatorColor(stat, amount);
                entries.Add((GetBuffIcon(stat, amount), color, AlwaysBorderColor));
            }

            foreach (var buff in state.activeBuffs)
            {
                Color color = GetIndicatorColor(buff);
                entries.Add((GetBuffIcon(buff.statType, buff.amount), color, color));
            }

            foreach (var dot in state.damageOverTimes)
            {
                Sprite icon = buffIconConfig != null ? buffIconConfig.dotIcon : null;
                entries.Add((icon, UIConfig.DotColor, UIConfig.DotColor));
            }

            if (entries.Count == 0) return;

            int count = Mathf.Min(entries.Count, maxIndicators);
            EnsureOverlay();

            // 체력바 바로 아래 한 줄 (월드 단위, 홀더 기준)
            float indicatorY = worldBarY - (worldBarHeight * 0.5f + worldIndicatorGap + worldIndicatorSize * 0.5f);
            float startX = -worldBarWidth / 2f + 0.5f * worldIndicatorSize;

            const float symbolFraction = 0.72f;

            for (int i = 0; i < count; i++)
            {
                var (sprite, color, borderColor) = entries[i];

                // 컨테이너
                GameObject go = new GameObject($"Indicator_{i}");
                go.transform.SetParent(_overlay, false);
                go.transform.localPosition = new Vector3(startX + i * worldIndicatorSpacing, indicatorY, 0f);
                go.transform.localScale = new Vector3(worldIndicatorSize, worldIndicatorSize, 1f);

                // 테두리 (버프 색)
                GameObject border = new GameObject("Border");
                border.transform.SetParent(go.transform, false);
                border.transform.localScale = Vector3.one;
                SpriteRenderer borderSr = border.AddComponent<SpriteRenderer>();
                borderSr.sprite = _whiteSprite;
                borderSr.color = borderColor;
                borderSr.sortingOrder = 7;

                // 배경 (어두운 색)
                GameObject bg = new GameObject("BG");
                bg.transform.SetParent(go.transform, false);
                bg.transform.localScale = new Vector3(0.82f, 0.82f, 1f);
                SpriteRenderer bgSr = bg.AddComponent<SpriteRenderer>();
                bgSr.sprite = _whiteSprite;
                bgSr.color = new Color(0.1f, 0.1f, 0.18f, 1f);
                bgSr.sortingOrder = 8;

                // 심볼
                if (sprite != null)
                {
                    GameObject symbol = new GameObject("Symbol");
                    symbol.transform.SetParent(go.transform, false);
                    float symScale = symbolFraction / sprite.bounds.size.x;
                    symbol.transform.localScale = new Vector3(symScale, symScale, 1f);
                    SpriteRenderer symSr = symbol.AddComponent<SpriteRenderer>();
                    symSr.sprite = sprite;
                    symSr.color = color;
                    symSr.sortingOrder = 9;
                }

                _indicatorObjects.Add(go);
            }
        }

        // 상시 효과로 아이콘을 띄울 스탯
        static readonly StatType[] AlwaysIconStats = { StatType.ATK, StatType.SPD, StatType.DEF, StatType.DamageReceived };
        static readonly Color AlwaysBorderColor = new Color(1f, 0.85f, 0.35f);   // 금색 (시전자 빛남과 같은 색)

        Sprite GetBuffIcon(StatType stat, int amount)
        {
            if (buffIconConfig == null) return null;
            return stat == StatType.DamageReceived
                ? buffIconConfig.GetDamageReceivedIcon(amount > 0)
                : buffIconConfig.GetIcon(stat);
        }

        Color GetIndicatorColor(ActiveBuff buff) => GetIndicatorColor(buff.statType, buff.amount);

        Color GetIndicatorColor(StatType stat, int amount)
        {
            if (UIConfig.IsStatusEffect(stat)) return UIConfig.StatusColor;
            if (stat == StatType.DamageReceived)
                return amount < 0 ? UIConfig.BuffColor : UIConfig.DebuffColor;
            return amount >= 0 ? UIConfig.BuffColor : UIConfig.DebuffColor;
        }

        // ─── 스킬 시전자 빛남 ─────────────────────────────────────
        static readonly Color CastGlowColor = new Color(1f, 0.85f, 0.35f);
        const float CastGlowWorldSize = 1.35f;   // 빛 원판 지름 (월드 단위, 칸 1개 ≈ 1)
        static Sprite _glowSprite;
        GameObject _castGlow;
        Sequence   _castGlowSeq;
        int        _baseSortingOrder;

        /// <summary>스킬 시전 시 기물 뒤에서 금색 빛이 두 번 맥동 + 살짝 커졌다 돌아옴 (약 0.9초)</summary>
        public void PlayCastGlow()
        {
            if (spriteRenderer == null || spriteRenderer.sprite == null) return;
            StopCastGlow();

            // 빛이 기물 뒤·타일 위에 오도록 잠시 기물 정렬 순서를 올림 (타일 0 / 하이라이트 2 / 체력바 5+)
            _baseSortingOrder = spriteRenderer.sortingOrder;
            spriteRenderer.sortingOrder = 4;

            _castGlow = new GameObject("CastGlow");
            _castGlow.transform.SetParent(transform, false);
            _castGlow.transform.position = spriteRenderer.bounds.center;
            float s = CastGlowWorldSize / Mathf.Max(0.0001f, transform.localScale.x);
            _castGlow.transform.localScale = new Vector3(s, s, 1f);

            var sr = _castGlow.AddComponent<SpriteRenderer>();
            sr.sprite = GetGlowSprite();
            sr.sortingLayerID = spriteRenderer.sortingLayerID;
            sr.sortingOrder = 3;
            Color c = CastGlowColor; c.a = 0f;
            sr.color = c;

            Vector3 baseScale = transform.localScale;
            _castGlowSeq = DOTween.Sequence()
                .Append(sr.DOFade(0.9f, 0.15f))
                .Join(transform.DOScale(baseScale * 1.08f, 0.15f))
                .Append(sr.DOFade(0.35f, 0.2f))
                .Join(transform.DOScale(baseScale, 0.2f))
                .Append(sr.DOFade(0.8f, 0.18f))
                .Append(sr.DOFade(0f, 0.35f))
                .SetLink(gameObject)
                .OnKill(() =>
                {
                    if (this == null) return;   // 기물 파괴로 끝난 경우
                    transform.localScale = baseScale;
                    if (spriteRenderer != null) spriteRenderer.sortingOrder = _baseSortingOrder;
                    if (_castGlow != null) Destroy(_castGlow);
                    _castGlow = null;
                });
        }

        void StopCastGlow()
        {
            if (_castGlowSeq != null && _castGlowSeq.IsActive()) _castGlowSeq.Kill();
            _castGlowSeq = null;
        }

        /// <summary>가운데가 밝고 가장자리로 갈수록 투명해지는 원 (코드로 한 번만 생성)</summary>
        static Sprite GetGlowSprite()
        {
            if (_glowSprite != null) return _glowSprite;
            const int N = 64;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[N * N];
            float r = (N - 1) * 0.5f;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float d = Mathf.Sqrt((x - r) * (x - r) + (y - r) * (y - r)) / r;  // 0 중심 ~ 1 가장자리
                    float a = Mathf.Clamp01(1f - d);
                    px[y * N + x] = new Color(1f, 1f, 1f, a * a);
                }
            tex.SetPixels(px);
            tex.Apply();
            _glowSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), N);
            return _glowSprite;
        }

        // 피격 플래시 효과
        public IEnumerator PlayHitEffect()
        {
            for (int i = 0; i < 2; i++)
            {
                spriteRenderer.color = Color.red;
                yield return new WaitForSeconds(0.05f);

                spriteRenderer.color = originalColor;
                yield return new WaitForSeconds(0.05f);
            }
        }

        // 사망 효과
        public IEnumerator PlayDeathEffect()
        {
            float duration = 0.3f;
            float elapsed = 0f;

            Vector3 originalScale = transform.localScale;
            Color startColor = spriteRenderer.color;
            Color bgStartColor = hpBarBg != null ? hpBarBg.color : Color.clear;
            Color fillStartColor = hpBarFill != null ? hpBarFill.color : Color.clear;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = elapsed / duration;

                transform.localScale = Vector3.Lerp(originalScale, originalScale * 1.2f, t);

                Color c = startColor;
                c.a = 1 - t;
                spriteRenderer.color = c;

                if (hpBarBg != null)
                {
                    Color bg = bgStartColor;
                    bg.a = (1 - t) * bgStartColor.a;
                    hpBarBg.color = bg;
                }

                if (hpBarFill != null)
                {
                    Color fill = fillStartColor;
                    fill.a = 1 - t;
                    hpBarFill.color = fill;
                }

                yield return null;
            }
        }
    }
}