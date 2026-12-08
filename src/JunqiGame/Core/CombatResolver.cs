namespace JunqiGame.Core;

public readonly record struct CombatResolution(
    CombatOutcome Outcome,
    bool AttackerSurvived,
    bool DefenderSurvived,
    Side? RevealedFlagSide);

public static class CombatResolver
{
    /// <summary>
    /// 标准中国军棋战斗裁决（持久雷规则）。
    /// </summary>
    public static CombatResolution Resolve(Piece attacker, Piece defender)
    {
        // 1. 攻打军旗：任何能移动的棋子（含炸弹）皆可夺旗直接获胜
        if (defender.Type == PieceType.Flag)
        {
            return new CombatResolution(
                CombatOutcome.FlagCaptured,
                AttackerSurvived: true,
                DefenderSurvived: false,
                RevealedFlagSide: null);
        }

        // 2. 进攻方为炸弹：与除军旗外的任何棋子同归于尽
        if (attacker.Type == PieceType.Bomb)
        {
            Side? revealed = defender.Type == PieceType.Commander ? defender.Owner : null;
            return new CombatResolution(
                CombatOutcome.MutualDestruction,
                AttackerSurvived: false,
                DefenderSurvived: false,
                RevealedFlagSide: revealed);
        }

        // 3. 防守方为炸弹：进攻方与炸弹同归于尽
        if (defender.Type == PieceType.Bomb)
        {
            Side? revealed = attacker.Type == PieceType.Commander ? attacker.Owner : null;
            return new CombatResolution(
                CombatOutcome.MutualDestruction,
                AttackerSurvived: false,
                DefenderSurvived: false,
                RevealedFlagSide: revealed);
        }

        // 4. 防守方为地雷（持久雷规则）
        if (defender.Type == PieceType.Mine)
        {
            if (attacker.Type == PieceType.Sapper)
            {
                return new CombatResolution(
                    CombatOutcome.MineDefused,
                    AttackerSurvived: true,
                    DefenderSurvived: false,
                    RevealedFlagSide: null);
            }

            Side? revealed = attacker.Type == PieceType.Commander ? attacker.Owner : null;
            return new CombatResolution(
                CombatOutcome.HitMineDied,
                AttackerSurvived: false,
                DefenderSurvived: true, // 地雷保留在原地
                RevealedFlagSide: revealed);
        }

        // 5. 常规军衔对撞：司令(9) > 军长(8) > 师长(7) > 旅长(6) > 团长(5) > 营长(4) > 连长(3) > 排长(2) > 工兵(1)
        int atkRank = (int)attacker.Type;
        int defRank = (int)defender.Type;

        if (atkRank > defRank)
        {
            Side? revealed = defender.Type == PieceType.Commander ? defender.Owner : null;
            return new CombatResolution(
                CombatOutcome.AttackerWon,
                AttackerSurvived: true,
                DefenderSurvived: false,
                RevealedFlagSide: revealed);
        }

        if (atkRank < defRank)
        {
            Side? revealed = attacker.Type == PieceType.Commander ? attacker.Owner : null;
            return new CombatResolution(
                CombatOutcome.DefenderWon,
                AttackerSurvived: false,
                DefenderSurvived: true,
                RevealedFlagSide: revealed);
        }

        // 同级同归于尽
        Side? commanderMutualSide = null;
        if (attacker.Type == PieceType.Commander)
        {
            // 若双方司令同归于尽，双方军旗均应亮明（在 Engine 中也会同时检测双方司令存活状态）
            commanderMutualSide = defender.Owner;
        }

        return new CombatResolution(
            CombatOutcome.MutualDestruction,
            AttackerSurvived: false,
            DefenderSurvived: false,
            RevealedFlagSide: commanderMutualSide);
    }
}
