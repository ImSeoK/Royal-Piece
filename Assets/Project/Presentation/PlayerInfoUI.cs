using UnityEngine;
using TMPro;
using Chess.Core;

namespace Chess.Presentation
{
    public class PlayerInfoUI : MonoBehaviour
    {
        public TextMeshProUGUI playerNameText;
        public TextMeshProUGUI recordText;

        public void UpdateInfo(PlayerData playerData)
        {
            if (playerData == null) return;

            // 이름
            if (playerNameText != null)
            {
                playerNameText.text = playerData.GetDisplayName();
            }

            // 둘째 줄: 랭크 등급 · 점수 (등급 색). AI는 "AI 대전"
            if (recordText != null)
            {
                if (playerData.isAI)
                {
                    recordText.text  = "AI 대전";
                    recordText.color = Color.white;
                }
                else if (playerData.rankPoints >= 0)
                {
                    int pts = playerData.rankPoints;
                    recordText.text  = $"{RankSystem.GetRankName(pts)} · {pts}pt";
                    recordText.color = RankSystem.GetTierColor(pts);
                }
                else
                {
                    recordText.text = "";
                }
            }
        }
    }
}