using System.Globalization;

namespace StickmanStrikes;

internal static class WorldRules
{
    internal const int Members = 7;
    internal const int Prisoners = 16;
    internal const int BaseProperties = 4;
    internal const int UnitTags = 33;
    internal const int HorseUid = 42;
    internal const int Mounted = 15;
    internal const int Compatibility = 143;
    internal const int Relation = 144;
    internal const int Salary = 146;

    internal static string UnitName(Pb unit)
    {
        string name = unit.Text(27);
        return Ui.T(string.IsNullOrWhiteSpace(name) ? unit.Text(2) : name);
    }

    internal static bool CanRide(Pb unit, string[][] unitCfg) =>
        !unit.Ints(UnitTags).Contains(Mounted) &&
        FindConfig(unitCfg, unit.Text(2)) is { Length: > 12 } row && row[12] == "1";

    internal static bool IsMount(Pb unit) =>
        unit.All(6).Any(trait => trait.Text(1) == "可骑乘");

    internal static bool CanRecruit(Pb unit, string[][] unitCfg) =>
        FindConfig(unitCfg, unit.Text(2)) is { Length: > 22 } row &&
        row[22].Split(',').Contains("可招募", StringComparer.Ordinal);

    internal static string[]? FindConfig(string[][] rows, string id) =>
        rows.FirstOrDefault(row => row.Length > 0 && row[0] == id);

    internal static int LocationType(Pb location, string[][] cfg) =>
        FindConfig(cfg, location.Text(1)) is { Length: > 3 } row &&
        int.TryParse(row[3], CultureInfo.InvariantCulture, out int type) ? type : 0;

    internal static bool IsShareBusiness(Pb building, string[][] cfg) =>
        FindConfig(cfg, building.Text(11)) is { Length: > 11 } row &&
        int.TryParse(row[11], CultureInfo.InvariantCulture, out int type) &&
        type is >= 1 and <= 6 or 9 or 10 or 13 or 14;

    internal static bool HasCurrentBuildings(Pb location) =>
        StringEntry(location, 29, "攻城版本")?.Float(2) == 1 &&
        location.All(10).Any(building => building.Text(11).Length > 0);

    internal static bool KeepsTownRelation(Pb location) =>
        StringEntry(location, 29, "攻城版本")?.Float(2) != 1 || location.All(10).Count > 0;

    internal static Pb? StringEntry(Pb message, int field, string key) =>
        message.All(field).SingleOrDefault(entry => entry.Text(1) == key);

    internal static Pb? IntEntry(Pb message, int field, int key) =>
        message.All(field).SingleOrDefault(entry => entry.Int(1) == key);

    internal static float Property(Pb unit, int property) =>
        IntEntry(unit, BaseProperties, property)?.Float(2) ?? 0;

    internal static void SetIntMapFloat(Pb message, int field, int key, float value)
    {
        Pb? entry = IntEntry(message, field, key);
        if (entry is not null)
        {
            entry.Set(2, value);
            return;
        }
        entry = new Pb();
        entry.Set(1, key);
        entry.Set(2, value);
        message.Add(field, entry);
    }

    internal static Pb Member(Pb team, int field, int uid)
    {
        Require(uid != 0, "角色 UID 為零，無法確認操作對象。");
        return team.All(field).SingleOrDefault(unit => unit.Int(1) == uid)
            ?? throw new InvalidOperationException("所選角色已離開清單，請重新選取。");
    }

    internal static bool TeamIsInBattle(Pb team) => team.Int(4) != 0;

    internal static void RequirePeace(Pb team) =>
        Require(!TeamIsInBattle(team), "此進度仍在戰鬥中，請在大地圖另存一份進度。");

    internal static void Promote(Pb team, int uid, int salary, string[][] unitCfg)
    {
        RequirePeace(team);
        Pb unit = Member(team, Prisoners, uid);
        Require(CanRecruit(unit, unitCfg), "遊戲圖鑑沒有將此俘虜標為可招募。");
        var members = team.All(Members);
        Require(team.Int(1) != 0 && members.All(member => member.Int(1) != uid), "隊伍或俘虜的 UID 有衝突。");
        Require(unit.Int(HorseUid) == 0 && !unit.Ints(UnitTags).Contains(Mounted), "此俘虜帶有坐騎關聯，無法移入隊伍。");
        var row = FindConfig(unitCfg, unit.Text(2))!;
        int heroCount = members.Count(member =>
            FindConfig(unitCfg, member.Text(2)) is { Length: > 22 } cfg &&
            cfg[22].Split(',').Contains("勇者", StringComparer.Ordinal));
        Require(!row[22].Split(',').Contains("勇者", StringComparer.Ordinal) || heroCount < 5, "隊伍已有 5 位勇者。");
        float storedSalary = salary;
        Require(salary >= 0 && (double)storedSalary == salary, "基礎薪資須為可精確保存的非負整數。");
        unit.Set(3, team.Int(1));
        SetIntMapFloat(unit, BaseProperties, Salary, salary);
        team.Remove(Prisoners, unit);
        team.Add(Members, unit);
    }

    internal static void Release(Pb team, int uid)
    {
        RequirePeace(team);
        Pb unit = Member(team, Prisoners, uid);
        Require(unit.Int(HorseUid) == 0 && !unit.Ints(UnitTags).Contains(Mounted) &&
            !team.All(Members).Any(member => member.Int(HorseUid) == uid), "此俘虜仍有坐騎關聯，無法釋放。");
        team.Remove(Prisoners, unit);
    }

    internal static void Mount(Pb team, int riderUid, int mountUid, string[][] unitCfg)
    {
        RequirePeace(team);
        Require(riderUid != mountUid, "騎手和坐騎必須是不同隊員。");
        Pb rider = Member(team, Members, riderUid);
        Pb horse = Member(team, Members, mountUid);
        Require(CanRide(rider, unitCfg), "所選騎手缺少可騎乘的人形範本。");
        Require(IsMount(horse), "所選隊員沒有可騎乘特性。");
        Pb? oldHorse = Partner(team, rider);
        Pb? oldRider = Partner(team, horse);
        if (oldHorse == horse)
            return;
        if (oldHorse is not null)
            ClearPair(rider, oldHorse);
        if (oldRider is not null)
            ClearPair(oldRider, horse);
        rider.Set(HorseUid, mountUid);
        horse.Set(HorseUid, riderUid);
        horse.Add(UnitTags, Mounted);
    }

    internal static void Unmount(Pb team, int uid)
    {
        RequirePeace(team);
        Pb selected = Member(team, Members, uid);
        Pb? partner = Partner(team, selected);
        Require(partner is not null, "此隊員目前沒有坐騎配對。");
        ClearPair(selected, partner!);
    }

    private static Pb? Partner(Pb team, Pb unit)
    {
        int uid = unit.Int(1);
        int partnerUid = unit.Int(HorseUid);
        var inbound = team.All(Members).Where(candidate => candidate.Int(HorseUid) == uid).ToArray();
        if (partnerUid == 0)
        {
            Require(inbound.Length == 0 && !unit.Ints(UnitTags).Contains(Mounted), "坐騎配對記錄不完整。");
            return null;
        }
        Require(partnerUid != uid, "坐騎 UID 指向自身。");
        Pb partner = Member(team, Members, partnerUid);
        Require(inbound.Length == 1 && inbound[0] == partner &&
            unit.Ints(UnitTags).Contains(Mounted) != partner.Ints(UnitTags).Contains(Mounted),
            "坐騎配對不是有效的雙向關聯。");
        return partner;
    }

    private static void ClearPair(Pb first, Pb second)
    {
        foreach (Pb unit in new[] { first, second })
        {
            unit.Remove(HorseUid);
            if (unit.Ints(UnitTags).Contains(Mounted))
            {
                int[] otherTags = unit.Ints(UnitTags).Where(tag => tag != Mounted).ToArray();
                unit.Remove(UnitTags);
                foreach (int tag in otherTags)
                    unit.Add(UnitTags, tag);
            }
            if (IntEntry(unit, BaseProperties, Compatibility) is { } compatibility)
                compatibility.Set(2, 0f);
        }
    }

    internal static long BankBalance(Pb location) => checked(location.Long(35) * 10000 + location.Int(32));

    internal static void SetBankBalance(Pb location, long copper)
    {
        Require(copper >= 0, "銀行餘額須為非負整數。");
        location.Set(35, copper / 10000);
        location.Set(32, (int)(copper % 10000));
    }

    internal static void SetShares(Pb stock, float value)
    {
        Require(float.IsFinite(value) && value is >= 0 and <= 1000, "持股須介於 0 至 100%。");
        SetIntMapFloat(stock, 1, 1, value);
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
