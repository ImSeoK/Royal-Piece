using System.Collections.Generic;
using Chess.Core;

namespace Chess.Simulation
{
    /// <summary>
    /// 부활 (OnDeath 패시브 전용) — 사망한 대상을 HP 1로 되살림. 유닛당 게임 1회.
    /// 걸려 있던 지속 피해(독)는 제거 — 남겨두면 다음 틱에 바로 다시 사망.
    /// 사망 처리 쪽(GameManager·BattleSimulator)은 OnDeath 발동 후 살아 있으면 파괴를 생략.
    /// </summary>
    public class ReviveEffect : SkillEffect
    {
        public override void Execute(UnitState caster, List<UnitState> targets, BoardState board)
        {
            foreach (var target in targets)
            {
                if (target.IsAlive || target.reviveUsed) continue;
                target.reviveUsed  = true;
                target.currentHP   = 1;
                target.damageOverTimes.Clear();
            }
        }
    }
}
