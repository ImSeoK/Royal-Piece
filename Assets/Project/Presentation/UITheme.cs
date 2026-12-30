using UnityEngine;
using TMPro;

namespace Chess.Presentation
{
    /// <summary>
    /// 코드로 만드는 UI(임무판·토스트·판매 바 등)의 생김새를 한 곳에 모은 테마.
    /// 에셋 위치: Assets/Project/Resources/UI/UITheme.asset (Tools → UI → 테마 에셋 만들기)
    /// 여기 값을 Inspector에서 바꾸면 코드 수정 없이 모든 코드 UI에 반영. 에셋이 없으면 아래 기본값으로 동작.
    /// 스프라이트가 비어 있으면 각 UI가 원래 쓰던 이미지(또는 단색)로 대체.
    /// </summary>
    [CreateAssetMenu(fileName = "UITheme", menuName = "Royal Piece/UI Theme")]
    public class UITheme : ScriptableObject
    {
        public const string ResourcePath = "UI/UITheme";

        [Header("스프라이트 (Sliced로 쓰려면 Sprite Editor에서 Border 지정)")]
        [Tooltip("바·팝업·토스트 배경")]            public Sprite panelSprite;
        [Tooltip("목록 한 줄 배경 (비우면 패널 카드 이미지)")] public Sprite rowSprite;
        [Tooltip("강조 버튼 (받기·판매·확인)")]        public Sprite buttonSprite;
        [Tooltip("보조 버튼·탭 (취소·필터)")]          public Sprite chipSprite;
        [Tooltip("진행 막대")]                        public Sprite barSprite;
        [Tooltip("숫자 배지 (원형 추천)")]             public Sprite badgeSprite;

        [Header("폰트 (비우면 현재 씬 글꼴을 따라감)")]
        public TMP_FontAsset font;

        [Header("강조 / 보조 버튼")]
        public Color accent        = new Color(1f, 0.776f, 0.259f, 1f);      // #FFC642
        public Color accentText    = new Color(0.1f, 0.08f, 0.02f, 1f);
        public Color secondary     = new Color(0.478f, 0.522f, 0.659f, 1f);  // #7A85A8
        public Color secondaryText = Color.white;
        public Color disabled      = new Color(0.42f, 0.44f, 0.5f, 1f);

        [Header("패널")]
        public Color panelDark = new Color(0.078f, 0.102f, 0.18f, 0.95f);
        public Color toastBg   = new Color(0.07f, 0.09f, 0.15f, 0.92f);
        public Color rowBg     = new Color(1f, 1f, 1f, 0.045f);
        public Color divider   = new Color(1f, 0.776f, 0.259f, 0.6f);

        [Header("글자")]
        public Color textMain = Color.white;
        public Color textSub  = new Color(0.7f, 0.7f, 0.75f, 1f);
        public Color textDone = new Color(0.55f, 0.55f, 0.6f, 1f);
        public Color reward   = new Color(0.85f, 0.8f, 1f, 1f);
        [Tooltip("되돌릴 수 없는 행동 (계정 삭제)")]
        public Color danger   = new Color(0.753f, 0.376f, 0.376f, 1f);   // #C06060

        [Header("탭")]
        public Color tabOn      = new Color(0.71f, 0.48f, 1f, 0.95f);
        public Color tabOff     = new Color(1f, 1f, 1f, 0.06f);
        public Color tabTextOn  = new Color(0.08f, 0.05f, 0.14f, 1f);
        public Color tabTextOff = new Color(0.75f, 0.75f, 0.8f, 1f);

        [Header("진행 막대 / 배지")]
        public Color barBg   = new Color(0.245f, 0.245f, 0.245f, 1f);
        public Color barFill = new Color(0.71f, 0.48f, 1f, 1f);
        public Color barDone = new Color(1f, 0.776f, 0.259f, 1f);
        public Color badge   = new Color(0.9f, 0.22f, 0.22f, 1f);

        [Header("희귀도 (CLAUDE.md 등급 색상)")]
        public Color rarityCommon    = new Color(0.667f, 0.667f, 0.667f, 1f);  // #aaaaaa
        public Color rarityRare      = new Color(0.353f, 0.678f, 1f, 1f);      // #5aadff
        public Color rarityEpic      = new Color(0.710f, 0.482f, 1f, 1f);      // #b57bff
        public Color rarityLegendary = new Color(1f, 0.776f, 0.259f, 1f);      // #ffc642

        [Header("기물 카드 (확률표·사전 공용 UnitTile)")]
        public Color tileBg        = new Color(0.10f, 0.125f, 0.21f, 1f);
        public Color tileImageBg   = new Color(0.137f, 0.169f, 0.259f, 1f);   // #232b42
        public Color tileSilhouette = new Color(0.227f, 0.267f, 0.384f, 1f);  // 그림 없을 때 #3a4462
        [Tooltip("미보유(사전) 그림 색 — 곱해지는 색")] public Color tileDimTint = new Color(0.3f, 0.3f, 0.34f, 1f);
        [Range(0f, 1f)] public float tileDimAlpha = 0.55f;                     // 미보유 카드 전체 투명도
        public float tileBorder = 4f;

        [Header("글자 크기")]
        public float sizeTitle  = 34f;
        public float sizeBody   = 30f;
        public float sizeTab    = 28f;
        public float sizeSub    = 24f;
        public float sizeSmall  = 22f;
        public float sizeButton = 26f;
        public float sizeToast  = 30f;

        static UITheme _current;

        /// <summary>현재 테마. Resources/UI/UITheme 에셋, 없으면 기본값 인스턴스.</summary>
        public static UITheme Current
        {
            get
            {
                if (_current == null)
                {
                    _current = Resources.Load<UITheme>(ResourcePath);
                    if (_current == null)
                    {
                        _current = CreateInstance<UITheme>();
                        _current.hideFlags = HideFlags.DontSave;
                    }
                }
                return _current;
            }
        }
    }
}
