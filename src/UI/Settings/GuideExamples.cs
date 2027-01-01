using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.SettingsPage;
using Term = CombatStatistics.UI.ReportMetricFormula.Term;

namespace CombatStatistics.UI;

// Related terms share sample inputs. None of these values enter the run or preferences.
internal sealed partial class GuideExamples
{
    private sealed record Input(string Key,int Min,int Max,int Initial,int Step=1)
    {
        internal int Value=Initial;
    }
    private sealed record Example(Input Left,Input Right,Func<string,int,int,bool,Result> Read)
    {
        internal bool Enabled=true;
    }
    private sealed record Result(Term[] Formula,Term[]? Basis=null);

    private readonly Input plays=new("plays",1,10,3);
    private readonly Dictionary<string,Example> examples=new()
    {
        ["doom"]=new(new("hp",17,76,46),new("doom",0,60,50),Doom),
        ["block"]=new(new("block",0,40,20),new("attack",0,40,12),Block),
        ["assist"]=new(new("base",2,20,6,2),new("hits",1,5,1),Assist),
        ["poison"]=new(new("mine",1,20,6),new("ally",1,20,4),Poison),
        ["linear"]=new(new("mine",1,20,9),new("ally",0,20,1),Linear),
        ["shapley"]=new(new("base",2,20,6,2),new("strength",2,12,2,2),Shapley),
        ["timing"]=new(new("mine",1,10,2),new("ally",1,10,2),Timing),
        ["rate"]=new(new("damage",0,120,60),new("turns",1,10,5),Rate)
    };

    internal void Draw(VBoxContainer body,string key,string? demo)
    {
        var header=new HBoxContainer();
        body.AddChild(header);
        Text(header,ModText.Get("guide.example"),true);
        var formula=new ReportMetricFormula(body,"GuideExample");
        if(demo is "cardCopied" or "generated" or "forge" or "cardAutoPlayed")
        {
            DrawOrigin(body,header,formula,demo);
            return;
        }
        if(demo==null)
        {
            formula.Set(Fixed(key),ModText.Get("guide.case."+key));
            return;
        }
        var sample=examples[demo];
        var fields=new HFlowContainer();
        fields.AddThemeConstantOverride("h_separation",24);
        body.AddChild(fields);
        var basis=new ReportMetricFormula(body,"GuideBasis");
        var right=key=="eachDamage"?plays:sample.Right;
        if(right!=plays)
        {
            var change=new ReportSwitch("GuideSwitch",sample.Enabled,on=>{sample.Enabled=on;Update();});
            change.Button.AccessibilityName=ModText.Get("guide.toggle."+(key is "assist" or "bonus"?"self":demo));
            header.AddChild(change.Button);
            header.AddChild(new Label {Text=change.Button.AccessibilityName});
        }
        DrawInput(fields,sample.Left,Update);
        DrawInput(fields,right,Update);
        Update();

        void Update()
        {
            var result=sample.Read(key,sample.Left.Value,right.Value,sample.Enabled);
            if(result.Basis!=null)basis.Set(result.Basis);
            formula.Set(result.Formula);
        }
    }

    private static void DrawInput(Container fields,Input input,Action refresh)
    {
        var field=new VBoxContainer {CustomMinimumSize=new(190,0),SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        fields.AddChild(field);
        var label=Text(field,"");
        var slider=new HSlider {Name="GuideInput_"+input.Key,MinValue=input.Min,MaxValue=input.Max,
            Step=input.Step,Value=input.Value,CustomMinimumSize=new(0,28)};
        field.AddChild(slider);
        void Show()=>slider.AccessibilityName=label.Text=ModText.Get("guide.input."+input.Key,input.Value);
        Show();
        slider.ValueChanged+=v=>{input.Value=(int)v;Show();refresh();};
    }

    private static Term Metric(string key,decimal amount,string? sign=null,string? caption=null,string? hint=null)
    {
        string value=key switch
        {
            "stacks" or "doomStacks"=>MetricPresentation.StackAmount(amount),
            "share"=>N(amount)+"%",
            _=>N(amount)
        };
        return new(TermIcon(key),value,caption==null?TermName(key):ModText.Get(caption),sign,hint);
    }

    // Summing equal fractional shares can leave a decimal division residue.
    private static string EqualsSign(decimal amount)=>decimal.Round(amount,2)==decimal.Round(amount,12)?"=":"≈";

    private static Result Doom(string key,int hp,int layers,bool settled)
    {
        const int blocked=4,loss=16;
        int remaining=hp-loss;
        var ledger=new BattleLedger();
        ledger.RecordHit("A","enemy","card","",blocked,loss);
        ledger.ChangeStatus("enemy","DOOM","A","card",layers);
        if(settled && layers>=remaining)ledger.RecordStatusHit("enemy","DOOM",0,remaining);
        var card=CardBreakdown.For("A","card",ledger.Report.Hits,ledger.Report.Entries);
        var direct=Metric("directDamage",card.DirectDamage);
        var indirect=Metric("indirectDamage",card.EffectiveTriggered,
            hint:ModText.Get("damage.includedDoom",GameLabels.Doom,N(card.Doom)));
        var total=Metric("totalDamage",card.Total);
        var payout=Metric("effectiveDoom",card.Doom);
        var absorbed=Metric("blockAbsorbed",blocked,caption:"guide.blocked");
        var lost=Metric("enemyLoss",loss,caption:"guide.attackLoss");
        var left=Metric("hp",remaining,caption:"accolade.metric.hp",hint:ModText.Get("guide.remaining",hp,blocked+loss,blocked,remaining));
        string? result=key=="totalDamage"?ModText.Get("guide.fromDoom",GameLabels.Doom):payout.Caption;
        Term[] check=[Metric("doomStacks",layers,caption:"guide.stacks"),left with {Sign=layers>=remaining?"≥":"<"},
            payout with {Sign="→",Caption=settled?result:ModText.Get("guide.pending")}];
        Term[] health=[Metric("hp",hp,caption:"guide.startHp"),lost with {Sign="−"},left];
        return key switch
        {
            "damage"=>new([absorbed,Metric("enemyLoss",loss+card.Doom),Metric(key,card.Total)],check),
            "enemyLoss"=>new([lost,payout,Metric(key,loss+card.Doom)],[direct,absorbed with {Sign="−"},lost]),
            "directDamage"=>new([absorbed,lost,direct],[direct,indirect,total]),
            "indirectDamage"=>new([total,direct with {Sign="−"},indirect],check),
            "totalDamage"=>new([direct,indirect,total],check),
            _=>new(check,health)
        };
    }

    private static Result Block(string key,int gained,int attack,bool ally)
    {
        int used=Math.Min(gained,attack);
        var shield=Metric("blockGained",gained);
        var effective=Metric("blockAbsorbed",used);
        var left=Metric("blockGained",gained-used,caption:"guide.blockLeft");
        Term[] split=[Metric("absorbed",ally?0:used,caption:"guide.myBlock"),
            Metric("absorbed",ally?used:0,caption:"guide.allyBlock"),effective];
        Term[] total=[effective,left,shield];
        return key switch
        {
            "blockGained"=>new(total,split),
            "absorbed"=>new([effective,split[1] with {Sign="−"},split[0]],total),
            _=>new(split,total)
        };
    }

    private static Result Assist(string key,int damage,int hits,bool vulnerable)
    {
        int own=damage*hits,extra=vulnerable?own/2:0;
        var attacker=new PlayerScore(own+extra,0,extra);
        var dealt=Metric("damage",attacker.Dealt,caption:key=="assist"?"guide.allyDamage":null);
        var baseline=Metric("damage",own,caption:"guide.unboosted");
        Term[] baseHits=[Metric("damage",damage,caption:"common.baseDamage"),Metric("hitCount",hits,"×","guide.hits"),baseline];
        return key=="contribution"
            ?new([dealt,Metric("assist",attacker.Assist),Metric("receivedAssist",attacker.Received,"−"),
                Metric(key,attacker.Contribution)],baseHits)
            :new([dealt,baseline with {Sign="−"},Metric(key,extra)],baseHits);
    }

    private static Result Poison(string key,int mine,int ally,bool capped)
    {
        int loss=capped?Math.Min(5,mine+ally):mine+ally;
        var shares=BattleLedger.Allocate([new(){Amount=mine},new(){Amount=ally}],loss);
        var own=Metric("stacks",mine,caption:"guide.myStacks");
        var all=Metric("stacks",mine+ally,caption:"guide.allStacks");
        return new([Metric(key,loss),own with {Sign="×"},all with {Sign="÷"},
            Metric(key,shares[0].Amount,EqualsSign(shares[0].Amount),"guide.myShare")],
            [own,Metric("stacks",ally,caption:"guide.allyStacks"),all]);
    }

    private static Result Linear(string _,int mine,int ally,bool split)
    {
        const int prevented=12-9;
        int times=split?mine:1,perUse=mine/times;
        // Allocate each application separately, then combine the player's shares before rounding.
        var parts=new List<Contribution>(times+1);
        for(int i=0;i<times;i++)parts.Add(new(){PlayerId="A",Amount=perUse});
        if(ally>0)parts.Add(new(){PlayerId="B",Amount=ally});
        var shares=BattleLedger.Allocate(parts,prevented);
        decimal credit=shares.Where(p=>p.PlayerId=="A").Sum(p=>p.Amount);
        var own=Metric("stacks",mine,caption:"guide.myStacks");
        var weak=new Term(TermIcon("POWER.WEAK_POWER"),N(prevented),ModText.Get("guide.weakPrevented",GameLabels.Weak),
            Hint:ModText.Get("guide.case.damagePrevented"));
        return new([weak,own with {Sign="×"},Metric("stacks",mine+ally,"÷","guide.allStacks"),
                Metric("damagePrevented",credit,EqualsSign(credit),"guide.myShare",
                    ModText.Get("guide.splitResult",N(credit),N(prevented-credit),prevented))],
            [Metric("stacks",perUse,caption:"guide.perUse"),Metric("plays",times,"×","guide.applications"),own]);
    }

    private static Result Shapley(string _,int damage,int strength,bool vulnerable)
    {
        // Even inputs keep all four combinations integral in this two-effect example.
        decimal multiplier=vulnerable?1.5m:1;
        decimal alone=damage*multiplier,total=(damage+strength)*multiplier;
        var shares=BattleLedger.MarginalShares([damage,damage+strength,alone,total],2);
        var power=new Term(TermIcon("POWER.STRENGTH_POWER"),N(shares[0]),GameLabels.Strength);
        var status=new Term(TermIcon("POWER.VULNERABLE_POWER"),N(shares[1]),GameLabels.Vulnerable);
        return new([Metric("damage",damage,caption:"common.baseDamage"),power,status,Metric("damage",total)],
            [power with {Value=N(strength),Caption=ModText.Get("guide.alone",power.Caption)},
             status with {Value=N(alone-damage),Caption=ModText.Get("guide.alone",status.Caption)},
             Metric("bonus",total-alone-strength,caption:"guide.joint"),
             Metric("bonus",total-damage,caption:"guide.totalBoost")]);
    }

    private static Result Timing(string _,int mine,int ally,bool late)
    {
        const int boost=3;
        var both=BattleLedger.Allocate([new(){Amount=mine},new(){Amount=ally}],boost);
        Term[] Row(decimal first,decimal second,string caption)=>
            [Metric("bonus",first,caption:"guide.firstHit"),Metric("bonus",second,caption:"guide.secondHit"),
                Metric("assist",first+second,EqualsSign(first+second),caption)];
        return new(Row(late?boost:both[0].Amount,both[0].Amount,"guide.yourBoost"),
            Row(late?0:both[1].Amount,both[1].Amount,"guide.allyBoost"));
    }

    private static Result Rate(string key,int damage,int count,bool two)
    {
        Term[] Average(string metric,int divisor,Term unit)
        {
            decimal rate=CardPerformance.Rate(damage,divisor)!.Value;
            return [Metric("totalDamage",damage),unit with {Sign="÷"},Metric(metric,rate,EqualsSign(rate))];
        }
        if(key=="eachDamage")return new(Average(key,count,Metric("plays",count)));
        int copies=two?2:1;
        var held=Metric("turns",count*copies,caption:"guide.copyTurns");
        var elapsed=Metric("turns",count);
        var cards=Metric("generated",copies,caption:"guide.copies");
        if(key=="turns")return new([held,cards with {Sign="÷"},elapsed],Average("perTurn",count,elapsed));
        return new(key=="heldDamage"?Average(key,count*copies,held):Average(key,count,elapsed),
            [elapsed,cards with {Sign="×"},held]);
    }

    private static Term[] Fixed(string key)=>key switch
    {
        "totalBlock"=>[Metric("blockGained",28),Metric("summon",141),Metric("damagePrevented",4),
            Metric("summonLost",44,"−","guide.sacrifice"),Metric(key,129)],
        "damagePrevented"=>[Metric("damage",12,caption:"guide.before"),Metric("damage",9,"−","guide.after"),Metric(key,3)],
        "summon"=>[Metric(key,10),Metric("petHeal",6,"+","source.extraHealing"),Metric(key,16)],
        "protection"=>[Metric("blockGained",10),Metric("damagePrevented",2),Metric("summon",6),Metric(key,18)],
        "plays"=>[Metric(key,1,caption:"guide.first"),Metric("cardReplayed",1),Metric(key,2)],
        "cardReplayed"=>[Metric("plays",3),Metric("plays",1,"−","guide.first"),Metric(key,2)],
        "triggeredDamage"=>[Metric("plays",1),Metric(key,4,"→","damage.shortRelic")],
        "once"=>[Metric("triggeredDamage",4,caption:"guide.cardDetail"),Metric("damage",4,"↔","guide.relicDetail"),
            Metric("damage",4,"→","guide.playerTotal")],
        "upgrade"=>[Metric("damage",12,caption:"guide.after"),Metric("damage",8,"−","guide.before"),Metric(key,4)],
        "draw"=>[Metric(key,2,caption:"guide.planned"),Metric("generated",1,">","guide.space"),Metric(key,1,"→")],
        "energy"=>[Metric("energyLost",1,caption:"guide.spent"),Metric(key,1,caption:"guide.left"),Metric(key,2)],
        "heal"=>[Metric(key,6,caption:"guide.healing"),Metric("hp",2,">","guide.missingHp"),Metric(key,2,"→")],
        "stacks"=>[Metric(key,3),Metric(key,2),Metric(key,5)],
        "channel"=>[Metric("orbEvoke",1),Metric(key,1,caption:"guide.left"),Metric(key,2)],
        "orbEvoke"=>[Metric("channel",1),Metric(key,1,"→")],
        "eachBlock"=>[Metric("blockAbsorbed",18),Metric("plays",3,"÷"),Metric(key,6)],
        "heldBlock"=>[Metric("blockAbsorbed",18),Metric("turns",6,"÷","guide.copyTurns"),Metric(key,3)],
        "mean"=>[Metric("damage",100),Metric("turns",2,"÷","guide.fights"),Metric(key,50)],
        "share"=>[Metric("damage",30),Metric("damage",100,"÷","guide.teamDamage"),Metric(key,30)],
        _=>throw new ArgumentOutOfRangeException(nameof(key))
    };
}
