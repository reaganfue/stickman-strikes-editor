using System.IO;
using System.Reflection;

namespace StickmanStrikes;

internal static class BattleChecks
{
    private enum Stat { Hp = 10, Mana = 11, Stm = 12, Anger = 14, Power = 15 }
    private sealed class Holder
    {
        public Dictionary<Stat,float> Values { get; } = new();
        public float GetProperty(Stat key) => key == Stat.Power ? 3 : 100;
        public float GetPropertyDynamic(Stat key) => Values.GetValueOrDefault(key,1);
        public void ChangePropertyDynamic(Stat key, float delta, bool notify) =>
            Values[key] = GetPropertyDynamic(key) + delta;
    }
    private sealed class Role
    {
        public string Name(int mode) => "樣本";
    }
    private sealed class Fighter(Role role, object team)
    {
        public bool alive { get; set; } = true;
        public bool inBattle { get; set; } = true;
        public Role data { get; } = role;
        public object center { get; } = new { data = team };
        public Holder Propertys { get; } = new();
    }

    public static void Run()
    {
        var dll = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory,LiveSandbox.LiveAssembly));
        var bridge = dll.GetType("StickmanStrikes.Bridge",true)!;
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        FieldInfo Field(string key) => bridge.GetField(key,flags) ?? throw new MissingFieldException(key);
        object? Invoke(string name, params object[] args) => bridge.GetMethod(name,flags)!.Invoke(null,args);
        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        var hero = new Role();
        var friend = new Role();
        var team = new { roleDatas = new[] { hero, friend }, bag = new { money = new { gold=0, silver=0, copper=0 } } };
        var player = new Fighter(hero,team);
        var ally = new Fighter(friend,team);
        var enemy = new Fighter(new Role(),new object());
        var battle = new { units = new Dictionary<int,Fighter> { [1]=player, [2]=ally, [3]=enemy } };
        Field("battle").SetValue(null,battle);
        Field("mainRole").SetValue(null,hero);
        Field("team").SetValue(null,team);
        Field("property").SetValue(null,typeof(Stat));
        Field("stage").SetValue(null,"battle");
        var request = new Dictionary<string,string>
        {
            ["owner"]=Guid.NewGuid().ToString("N"), ["version"]=LiveWire.Version,
            ["session"]=(string)Field("Session").GetValue(null)!, ["generation"]=(string)Field("generation").GetValue(null)!,
            ["target"]="hero", ["mana"]="1"
        };
        void Poll(bool stale=false)
        {
            request["time"] = stale ? "0" : LiveWire.Timestamp();
            var response = (Dictionary<string,string>)Invoke("ReadRequest",request)!;
            Require(response.Value("error") == "", response.Value("error"));
        }
        bool Block(Fighter unit, Stat stat, float amount=-5, bool set=false) =>
            (bool)Invoke("PreventSpend",unit.Propertys,stat,amount,set)!;
        bool NoStagger(Fighter unit) => (bool)Invoke("NoStagger",unit)!;
        Poll();
        Require(player.Propertys.GetPropertyDynamic(Stat.Mana)==100 && Block(player,Stat.Mana) &&
            !Block(player,Stat.Stm) && !Block(ally,Stat.Mana) && !Block(enemy,Stat.Mana), "單開魔力只保護主角。");
        Require(!Block(player,Stat.Mana,5) && !Block(player,Stat.Mana,100,true) && !Block(player,Stat.Hp),
            "回復、同值更新及生命結算必須保留。");
        Require(!NoStagger(player),"取消受擊硬直預設關閉。");
        request["noStagger"]="1";
        Poll();
        Require(NoStagger(player) && !NoStagger(ally) && !NoStagger(enemy) &&
            (float)Invoke("Damage",player,new object(),20f)! == 20f, "取消硬直不應免傷或影響未選取的單位。");
        request["target"]="team";
        request["stamina"]=request["anger"]="1";
        Poll();
        Require(NoStagger(ally) && !NoStagger(enemy), "切換全隊後只保護己方隊員。");
        foreach (var stat in new[] { Stat.Mana,Stat.Stm,Stat.Anger,Stat.Power })
        {
            Require(Block(ally,stat) && Block(player,stat,0,true) && !Block(enemy,stat) &&
                ally.Propertys.GetPropertyDynamic(stat)==ally.Propertys.GetProperty(stat) &&
                enemy.Propertys.GetPropertyDynamic(stat)==1, $"全隊不減、補滿與敵方對照 {stat}");
        }
        request.Remove("stamina");
        request.Remove("noStagger");
        player.Propertys.Values[Stat.Mana]=8;
        Poll();
        Require(!NoStagger(player) && !Block(player,Stat.Stm) && Block(player,Stat.Power) && player.Propertys.Values[Stat.Mana]==100,
            "停用硬直保護與體力後，其他選項仍補滿。");
        request["noStagger"]="1";
        Poll();
        ally.alive=false;
        Require(!Block(ally,Stat.Mana) && !NoStagger(ally),"已陣亡隊員不再保護。");
        Poll(true);
        Require(!Block(player,Stat.Mana) && !NoStagger(player),"連線逾時應解除保護。");
        Poll();
        Invoke("Invalidate");
        Poll();
        Require(!Block(player,Stat.Power) && !NoStagger(player),"換場不能繼續套用舊指令。");
    }
}
