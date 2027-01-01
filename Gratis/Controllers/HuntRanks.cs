using System;
using System.Collections.Generic;
using Gratis.Rendering;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace Gratis.Controllers;

internal sealed class HuntRanks(Func<ExcelSheet<TerritoryType>> getTerritories) {
    private uint? cachedTerritoryId;
    private Dictionary<(uint NameId, uint BaseId), HuntRank> ranks = [];

    public HuntRank Get(uint territoryId, uint nameId, uint baseId) {
        if (cachedTerritoryId != territoryId) {
            ranks = Load(territoryId);
            cachedTerritoryId = territoryId;
        }
        return ranks.GetValueOrDefault((nameId, baseId));
    }

    private Dictionary<(uint NameId, uint BaseId), HuntRank> Load(uint territoryId) {
        var result = new Dictionary<(uint NameId, uint BaseId), HuntRank>();
        try {
            if (getTerritories().GetRowOrDefault(territoryId)?.NotoriousMonsterTerritory.ValueNullable is not { } territory
                || territory.RowId == 0)
                return result;
            foreach (var reference in territory.NotoriousMonsters) {
                if (reference.RowId == 0 || reference.ValueNullable is not { } row) continue;
                var nameId = row.BNpcName.RowId;
                var baseId = row.BNpcBase.RowId;
                var rank = Classify(nameId, baseId, row.Rank);
                if (rank != HuntRank.None)
                    result[(nameId, baseId)] = rank;
            }
        }
        catch (Exception error) {
            Service.Log.Debug(error, "Hunt rank data unavailable for territory {TerritoryId}", territoryId);
            result.Clear();
        }
        return result;
    }

    internal static HuntRank Classify(uint nameId, uint baseId, int sheetRank) {
        // The sheet lists SS event minions as B and the SS bosses as S.
        if (nameId == 0 || baseId == 0 || (nameId, baseId) is (8916, 10755) or (10616, 13938) or (13407, 17777))
            return HuntRank.None;
        return sheetRank switch {
            1 => HuntRank.B,
            2 => HuntRank.A,
            3 when (nameId, baseId) is (8915, 10422) or (10615, 13775) or (13406, 17732) => HuntRank.SS,
            3 => HuntRank.S,
            _ => HuntRank.None,
        };
    }
}
