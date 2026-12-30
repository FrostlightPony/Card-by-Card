using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

public static class DeckProjection
{
    public static bool SameFace(DeckCardSnapshot first, DeckCardSnapshot second) => CardIdentity.SameFace(first, second);

    private static (string Instance,GeneratedCardReport? Anonymous) GeneratedInstance(GeneratedCardReport generated)
    {
        if(generated.Card?.RunInstanceId is { Length:>0 } run)return ("run:"+run,null);
        if(generated.InstanceId.Length>0)return ("local:"+generated.InstanceId,null);
        if(generated.Card?.InstanceId is { Length:>0 } local)return ("local:"+local,null);
        return ("",generated);
    }

    public static string CardSource(BattleReport battle,string player,string source)
        => SourceIdentity.CardSource(battle,player,source);

    // Replacement cards can keep the original run ID. Use the new combat ID,
    // scoped to its recipient, for both the origin and the first eligible turn.
    private static Dictionary<string,CardChangeReport> CombatOrigins(BattleReport battle,string player)
    {
        var origins=new Dictionary<string,CardChangeReport>();
        var groups=battle.CardChanges.Where(c=>c.RecipientId==player && c.Card.InstanceId.Length>0 &&
                c.Card.CardId.Length>0 && (c.IsCombatTransform || c.Metric=="combatCardAdded" && c.After>c.Before))
            .GroupBy(c=>c.Card.InstanceId);
        foreach(var group in groups)
        {
            var origin=group.FirstOrDefault(c=>c.IsCombatTransform)??group.First();
            if(group.Any(c=>c.Metric==origin.Metric && (c.Round!=origin.Round || c.Card.CardId!=origin.Card.CardId ||
                c.Source!=origin.Source || c.PlayerId!=origin.PlayerId || c.BeforeCard?.InstanceId!=origin.BeforeCard?.InstanceId)))continue;
            origins.Add(group.Key,origin);
        }
        return origins;
    }

    public static IReadOnlyList<DeckCardRow> For(IReadOnlyList<BattleReport> battles, string playerId,bool exactDefinitions=false,bool splitGeneratedByCreator=false,bool splitGeneratedBySource=false)
    {
        var rows = new Dictionary<(string Origin,string Scope,string Creator,string Source,string? Mod,CardIdentity.FaceKey Face), DeckCardRow>();
        var relevant = battles.Where(b => b.Players.Any(p => p.Id == playerId)).ToList();
        if(relevant.Count==0)return [];
        var permanent=PermanentDeckIdentity.Resolve(relevant.Select(b=>b.Players.First(p=>p.Id==playerId)).ToList(),exactDefinitions);
        foreach (var battle in relevant)
        {
            var player = battle.Players.First(p => p.Id == playerId);
            bool last = ReferenceEquals(battle, relevant[^1]);
            var deckInstances = new Dictionary<string, DeckCardRow>();
            var createdInstances = new Dictionary<string, DeckCardRow>();
            var transfers=splitGeneratedByCreator?TeamSupportHistory.Cards(battle)
                .Where(e=>e.Kind=="cardGiven" && e.RecipientId==playerId && e.Card?.InstanceId.Length>0)
                .ToLookup(e=>(e.Card!.InstanceId,e.Subject)):null;
            var runInstances = new Dictionary<string, DeckCardRow>();
            var observedInstances = new HashSet<(string, string)>();
            var played = new Dictionary<string,(string Source,DeckCardRow Row)>();
            var playedInstances = new Dictionary<(string Card,string Instance),DeckCardRow>();
            var seen = new HashSet<DeckCardRow>();
            var sources=new Dictionary<string,HashSet<DeckCardRow>>();
            var faces=new Dictionary<CardIdentity.FaceKey,HashSet<DeckCardRow>>();
            var definitionsByInstance=new Dictionary<string,HashSet<DeckCardRow>>();
            var permanentDefinitions=new Dictionary<(string,CardIdentity.FaceKey),DeckCardRow>();
            var localDefinitions=new Dictionary<(string,CardIdentity.FaceKey),DeckCardRow>();
            void RememberDefinition(DeckCardSnapshot face,DeckCardRow row)
            {
                if(!exactDefinitions || !face.ExternalModel || row.Origin!="deck" || face.RunInstanceId.Length==0)return;
                if(!definitionsByInstance.TryGetValue(face.RunInstanceId,out var variants))definitionsByInstance[face.RunInstanceId]=variants=[];
                variants.Add(row);
            }
            void RememberFace(DeckCardSnapshot face,DeckCardRow row)
            {
                var key=CardIdentity.Definition(face);
                if(!faces.TryGetValue(key,out var group))faces[key]=group=new();
                group.Add(row);
            }

            void Remember(string model,DeckCardRow row)
            {
                if(!sources.TryGetValue(model,out var variants))sources.Add(model,variants=new());
                variants.Add(row);
                seen.Add(row);
            }

            DeckCardRow Row(string origin, DeckCardSnapshot card,bool historical=false,string creator="",string source="",
                DeckCardRow.Departure departure=DeckCardRow.Departure.Unknown)
            {
                bool defined=exactDefinitions && card.ExternalModel;
                string scope = origin == "deck" && historical ? "historical"+departure : "";
                // Keep the physical pile for lifetime accounting and split console copies by provenance.
                // A replacement may inherit the original's run-level console marker.
                if(card.FromConsole && origin!="combatTransform")creator="console";
                var key = (origin,scope,creator,source,card.SourceMod,defined?CardIdentity.Definition(card):CardIdentity.Face(card));
                if (!rows.TryGetValue(key, out var row))
                {
                    row=DeckCardRow.FromFace(card);
                    if(origin=="combatTransform")
                    {
                        row.ConsoleCommand=null;
                        row.CommandAction=null;
                    }
                    row.Origin=origin;
                    row.LeftDeck=departure;
                    row.BattleId=origin=="deck"?"":scope;
                    row.GeneratedCreator=creator;
                    row.GenerationSource=source;
                    row.IsFallback=player.Deck==null;
                    rows.Add(key, row);
                }
                return row;
            }
            DeckCardRow Permanent(DeckCardSnapshot card)
            {
                if(!permanent.TryGetValue(card,out var destination))return Row("deck",card,true);
                var face=destination.Face;
                return Row("deck",face,destination.Departure!=null,departure:destination.Departure??default);
            }
            void Bind(DeckCardSnapshot card,DeckCardRow row,Dictionary<string,DeckCardRow> local)
            {
                RememberFace(card,row);
                if(exactDefinitions && row.Origin=="deck")
                {
                    if(permanent.TryGetValue(card,out var destination))
                    {
                        var visit=new DeckCardRow.Visit(battle,card,destination.Individual?destination.Face:null);
                        if(row.Visits.Count==0 || row.Visits[^1]!=visit)row.Visits.Add(visit);
                    }
                    var definition=CardIdentity.Definition(card);
                    if(card.RunInstanceId.Length>0)permanentDefinitions[(card.RunInstanceId,definition)]=row;
                    if(card.InstanceId.Length>0)localDefinitions[(card.InstanceId,definition)]=row;
                }
                if(card.InstanceId.Length>0)local[card.InstanceId]=row;
                if(card.RunInstanceId.Length>0)runInstances[card.RunInstanceId]=row;
                Remember(card.CardId,row);
                RememberDefinition(card,row);
            }
            foreach(var card in player.StartingDeck??[])
            {
                Bind(card,Permanent(card),deckInstances);
            }
            foreach(var card in player.Deck??[])
            {
                var row=Permanent(card);
                Bind(card,row,deckInstances);
                if(last)row.Count++;
            }
            var permanentInstances=new Dictionary<string,DeckCardRow>(runInstances);
            var plays=battle.Plays.Where(p=>p.PlayerId==playerId).ToList();
            var lastPlayedFaces=plays.Where(p=>p.InstanceId.Length>0 && p.Card!=null)
                .GroupBy(p=>p.InstanceId).ToDictionary(g=>g.Key,g=>g.Last().Card!);
            var arrivals=CombatOrigins(battle,playerId);
            bool Replacement(string id)=>arrivals.GetValueOrDefault(id)?.IsCombatTransform==true;
            var generatedGroups=battle.GeneratedCards.Where(g=>(g.RecipientId.Length>0?g.RecipientId:g.PlayerId)==playerId)
                .Where(g=>!Replacement(g.InstanceId.Length>0?g.InstanceId:g.Card?.InstanceId??""))
                .GroupBy(GeneratedInstance);
            var eligible=battle.GeneratedCards.Count>0 || arrivals.Count>0?TurnRates.Player(battle,player):null;
            var copies=new Dictionary<string,DeckCardRow.TemporaryCopy>();
            List<TurnSpan>? TemporaryTurns(int? start)=>start is not >0?null:
                eligible?.Where(t=>t.Last>=start.Value).Select(t=>new TurnSpan(Math.Max(start.Value,t.First),t.Last)).ToList();
            void AddCopy(DeckCardRow row,DeckCardRow.TemporaryCopy copy)
            {
                if(!(row.TemporaryCopies??=[]).Add(copy))return;
                row.ObserveOrigin(copy.Face);
                if(copy.Turns!=null)AddTurns(row,copy.Turns);
            }
            foreach (var group in generatedGroups)
            {
                var latest=group.Last();
                var initial=latest.Card??new DeckCardSnapshot{CardId=latest.CardId};
                string instance=latest.InstanceId.Length>0?latest.InstanceId:initial.InstanceId;
                var final=latest.FinalCard;
                if(final!=null && Replacement(final.InstanceId))final=null;
                var card=final ?? (initial.RunInstanceId.Length==0 ? lastPlayedFaces.GetValueOrDefault(instance) : null) ?? initial;
                var creation=group.LastOrDefault(g=>SourceIdentity.Known(g.Source))??latest;
                string creator=splitGeneratedByCreator?GeneratedCardHistory.CreatorGroup(creation):"";
                string source=splitGeneratedBySource && (creator=="player:"+playerId || creator=="mechanism")
                    ?RelicProjection.Id(battle,playerId,creation.Source)??CardSource(battle,playerId,creation.Source):"";
                var row=Row("generated",card,creator:creator,source:source);
                decimal created=group.Max(g=>g.Amount);
                row.Count+=(int)created;
                row.CreationDetails.Add((battle,creation,created,card));
                int? start=group.Where(g=>g.Round>0).Min(g=>g.Round);
                var copy=new DeckCardRow.TemporaryCopy(battle,TemporaryTurns(start),(int)created,creation);
                AddCopy(row,copy);
                foreach(var generated in group)
                {
                    string local=generated.InstanceId.Length>0?generated.InstanceId:generated.Card?.InstanceId??"";
                    if(local.Length>0)copies[local]=copy;
                    if(generated.Card!=null)Bind(generated.Card,row,createdInstances);
                    if(generated.InstanceId.Length>0)createdInstances[generated.InstanceId]=row;
                    Remember(generated.CardId,row);
                }
                Bind(card,row,createdInstances);
            }
            foreach(var (instance,change) in arrivals)
            {
                // A normal generation or transfer may also be observed as a pile move.
                if(!change.IsCombatTransform && (createdInstances.ContainsKey(instance) ||
                    deckInstances.ContainsKey(instance) || transfers?[(instance,change.Card.CardId)].Any()==true))continue;
                var card=lastPlayedFaces.GetValueOrDefault(instance)??change.Card;
                if(card.CardId!=change.Card.CardId)continue;
                string creator=splitGeneratedByCreator && change.PlayerId.Length>0?"player:"+change.PlayerId:"";
                string source=splitGeneratedBySource && SourceIdentity.Known(change.Source)
                    ?RelicProjection.Id(battle,change.PlayerId,change.Source)??CardSource(battle,change.PlayerId,change.Source):"";
                var row=Row(change.IsCombatTransform?"combatTransform":"combatAdded",card,creator:creator,source:source);
                row.Count++;
                createdInstances[instance]=row;
                var previous=change.BeforeCard is {} before && copies.TryGetValue(before.InstanceId,out var prior) &&
                    prior.Face?.CardId==before.CardId?prior:null;
                var copy=new DeckCardRow.TemporaryCopy(battle,TemporaryTurns(change.Round),change:change,previous:previous);
                copies[instance]=copy;
                AddCopy(row,copy);
                RememberFace(change.Card,row);
                Remember(card.CardId,row);
            }
            foreach (var play in plays)
            {
                var card = play.Card ?? new DeckCardSnapshot { CardId = play.CardId, UpgradeLevel = play.UpgradeLevel };
                DeckCardRow? row;
                if (!createdInstances.TryGetValue(play.InstanceId,out row) && !deckInstances.TryGetValue(play.DeckInstanceId,out row) &&
                    !runInstances.TryGetValue(card.RunInstanceId,out row))
                {
                    var senders=transfers?[(play.InstanceId,play.CardId)].Where(e=>e.Round>0 && e.Round<=play.Round)
                        .Select(e=>e.GiverId).Distinct().Take(2).ToList();
                    row = senders is {Count:1}?Row("observed",card,creator:"transfer:"+senders[0]):
                        play.DeckInstanceId.Length>0 ? Permanent(card) : Row("observed",card);
                    if (row.Origin == "observed")
                    {
                        if (play.InstanceId.Length == 0) row.CountKnown = false;
                        else if (observedInstances.Add((card.CardId, play.InstanceId))) row.Count++;
                    }
                }
                // Exact contribution details follow the played face. The deck history
                // follows a known instance through its transformation.
                if(exactDefinitions)
                {
                    var definition=CardIdentity.Definition(card);
                    if(row.Origin=="deck" && (permanentDefinitions.TryGetValue((card.RunInstanceId,definition),out var linked) ||
                        localDefinitions.TryGetValue((play.DeckInstanceId,definition),out linked)))row=linked;
                    else if(row.CardId!=card.CardId)
                        row=Row(row.Origin=="generated"?"generated":"observed",card,creator:row.GeneratedCreator,source:row.GenerationSource);
                    else if(card.ExternalModel && !CardIdentity.SameDefinition(card,row))
                        row=Row(row.Origin,card,creator:row.GeneratedCreator,source:row.GenerationSource);
                }
                // A changed combat face may have its own contribution row.
                if(row.IsTemporary && copies.TryGetValue(play.InstanceId,out var original))AddCopy(row,original);
                row.Played.Add((battle,play));
                Remember(play.CardId,row);
                if(play.Card!=null)RememberFace(play.Card,row);
                RememberDefinition(card,row);
                if(play.InstanceId.Length>0)
                {
                    deckInstances.TryAdd(play.InstanceId,row);
                    playedInstances[(card.CardId,play.InstanceId)]=row;
                }
                if(row.Origin=="deck" && card.RunInstanceId.Length>0)
                    permanentInstances.TryAdd(card.RunInstanceId,row);
                row.Plays++;
                if (play.Id.Length > 0) played[play.Id] = (play.CardId,row);
            }
            // A verified autoplay or replay identifies the action even when no arrival
            // was recorded. It proves neither creation nor lifetime in the deck.
            if(observedInstances.Count>0)
                foreach(var (change,play) in ExtraPlay.Confirmed(battle))
                {
                    if(play.PlayerId!=playerId || play.InstanceId.Length==0 ||
                        change.Card.InstanceId!=play.InstanceId || !played.TryGetValue(play.Id,out var target) ||
                        target.Row is not {Origin:"observed",GeneratedCreator:""} || target.Row.CardId!=play.CardId)continue;
                    (target.Row.PlayProviders??=[]).Add((battle,change));
                }
            if(player.DeckTurns!=null)
                foreach(var (instance,history) in player.DeckTurns)
                {
                    if(exactDefinitions && history.Definitions is {Count:>0} definitions)
                    {
                        var byRow=new Dictionary<DeckCardRow,List<TurnSpan>>();
                        foreach(var definition in definitions)
                        {
                            var key=(instance,CardIdentity.Definition(definition.Face));
                            var variant=permanentDefinitions.TryGetValue(key,out var linked)?linked:Row("deck",definition.Face);
                            Remember(definition.Face.CardId,variant);
                            RememberFace(definition.Face,variant);
                            if(!byRow.TryGetValue(variant,out var spans))byRow[variant]=spans=[];
                            spans.AddRange(definition.Turns);
                        }
                        foreach(var (variant,spans) in byRow)AddTurns(variant,spans);
                        continue;
                    }
                    if(definitionsByInstance.TryGetValue(instance,out var variants) && variants.Count>1)
                    {
                        foreach(var variant in variants)variant.TurnsUncertain=true;
                        continue;
                    }
                    if(!permanentInstances.TryGetValue(instance,out var row) && history.RemovedFace is {} removed)
                    {
                        row=Permanent(removed);
                        Bind(removed,row,deckInstances);
                    }
                    if(row!=null)AddTurns(row,history.Turns);
                }
            void AddTurns(DeckCardRow row,List<TurnSpan> turns)
            {
                if(row.Origin=="deck")row.CopyTurns+=TurnSpan.Count(turns);
                if(!row.Turns.TryGetValue(battle,out var spans))row.Turns[battle]=spans=[];
                spans.AddRange(turns);
            }
            DeckCardRow? Resolve(string id,string playId,string instance,CardIdentity.FaceKey? variant)
            {
                if(played.TryGetValue(playId,out var exact) && exact.Source==id) return exact.Row;
                if(playedInstances.TryGetValue((id,instance),out var exactRow))return exactRow;
                if(createdInstances.TryGetValue(instance,out exactRow) && exactRow.CardId==id)return exactRow;
                if(deckInstances.TryGetValue(instance,out exactRow) && exactRow.CardId==id)return exactRow;
                if(variant is {} key && key.Card==id)return faces.TryGetValue(key,out var group) && group.Count==1?group.First():null;
                sources.TryGetValue(id,out var variants);
                return variants is {Count:1}?variants.First():null;
            }
            // Attribute the change to the receiving physical card, independently of
            // provider credit. Never fall back to a same-name card for this lookup.
            foreach(var change in battle.CardChanges)
            {
                if(change.RecipientId!=playerId || !(CardChangeReport.IsBaseValue(change.Metric) ||
                    EffectMetrics.IsKeyword(change.Metric) || change.Metric is "cardReplay" or "cardReplayDecrease" or
                    "cardCostIncrease" or "cardCostDecrease" or "cardEnchanted" or "cardAfflicted" or "cardRemoved" or "cardUpgraded") ||
                    change.Before==change.After || change.Card.InstanceId.Length==0)continue;
                var face=change.Card;
                var target=playedInstances.GetValueOrDefault((face.CardId,face.InstanceId)) ??
                    createdInstances.GetValueOrDefault(face.InstanceId) ?? deckInstances.GetValueOrDefault(change.DeckInstanceId);
                if(target?.CardId==face.CardId)(target.Modifications??=[]).Add((battle,change));
            }
            DeckCardRow? UtilityRow(string source,string playId,string instance="")
            {
                string id=CardSource(battle,playerId,source);
                if(Resolve(id,playId,instance,null) is {} found)return found;
                sources.TryGetValue(id,out var variants);
                if(variants==null && !id.StartsWith("CARD.",StringComparison.Ordinal) &&
                    !battle.Sources.Any(s=>s.PlayerId==playerId && s.Id==id && s.Kind=="card")) return null;
                var unknown=Row("observed",new DeckCardSnapshot {CardId=id,UpgradeLevel=-1});
                unknown.CountKnown=false;
                seen.Add(unknown);
                return unknown;
            }
            var credited=new Dictionary<(string Source,string Metric),decimal>();
            foreach(var g in battle.GeneratedCards.Where(g=>g.PlayerId==playerId))
            {
                if(UtilityRow(g.Source,g.PlayId,g.SourceInstanceId??"") is not {} row) continue;
                row.GeneratedCards+=g.Amount;
                row.GeneratedDetails.Add((battle,g));
                var key=(g.Source,"generated");
                credited[key]=credited.GetValueOrDefault(key)+g.Amount;
            }
            foreach(var original in battle.Exhausts)
            {
                if(original.SourcePlayerId==playerId)
                {
                    var key=(original.Source,"exhaust");
                    credited[key]=credited.GetValueOrDefault(key)+1;
                }
                var e=original.Resolve(battle);
                if(e.SourcePlayerId!=playerId)continue;
                string instance=e.Self ? (e.DeckInstanceId.Length>0?e.DeckInstanceId:e.InstanceId) : "";
                if(UtilityRow(e.Source,e.PlayId,instance) is not {} row) continue;
                row.ExhaustedCards++;
                row.ExhaustDetails.Add((battle,e));
            }
            foreach(var entry in battle.Entries.Where(e=>e.PlayerId==playerId &&
                e.Metric is "blockGained" or "blockAbsorbed" or "blockBonus" or "blockBonusAbsorbed" or
                    "weakPrevented" or "damagePrevented" or "blockRetained" or "retainedAbsorbed" or "generated" or "exhaust"))
            {
                var key=(entry.Source,entry.Metric);
                decimal consumed=Math.Min(credited.GetValueOrDefault(key),entry.Amount);
                if(consumed>0) credited[key]-=consumed;
                decimal amount=entry.Amount-consumed;
                if(amount<=0 || UtilityRow(entry.Source,entry.PlayId,entry.SourceInstanceId??"") is not {} row) continue;
                if(entry.Metric is not ("generated" or "exhaust"))row.BlockDetails.Add((battle,entry));
                switch(entry.Metric)
                {
                    case "blockGained": row.BlockGained+=amount; break;
                    case "blockAbsorbed": row.BlockAbsorbed+=amount; break;
                    case "generated": row.GeneratedCards+=amount; break;
                    case "exhaust": row.ExhaustedCards+=amount; break;
                }
            }
            // Resolve all credits while this battle's card index is available.
            // Hits do not need a corresponding aggregate to identify a row.
            var covered=new Dictionary<(string Id,string Metric),decimal>();
            DeckCardRow? Credit(string id,string play,string metric,decimal amount,HitReport? hit,
                bool ally=false,DeckCardRow? provider=null,DeckCardRow.ExtraTrigger? extra=null,string? instance=null)
            {
                if(amount<=0 || UtilityRow(id,play,instance??"") is not {} row)return null;
                if(hit!=null)
                {
                    var key=(id,metric);
                    covered[key]=covered.GetValueOrDefault(key)+amount;
                }
                if(metric=="damage")
                {
                    if(hit!=null)row.AddDamage(battle,hit,amount,play);
                    else
                    {
                        row.Damage+=amount;
                        row.UnlocatedDamage.Add((battle,amount));
                    }
                }
                else if(row!=provider)
                    (row.DamageCredits??=[]).Add(new(battle,hit,play,metric,amount,ally,extra));
                return row;
            }
            void Damage(HitReport hit,Contribution? share)
            {
                var origin=EffectOrigin.FromHit(hit,share);
                decimal amount=share?.Amount??hit.Blocked+hit.HpLoss;
                var provider=origin.PlayerId==playerId?Credit(origin.Source,origin.PlayId,"damage",amount,hit,instance:origin.SourceInstanceId):null;
                if(!exactDefinitions || origin.TriggerPlayerId!=playerId || origin.Trigger.Length==0)return;
                string source=CardSource(battle,origin.PlayerId,origin.Source);
                if(!origin.HasSeparateTrigger(source))return;
                Credit(origin.Trigger,origin.TriggerPlayId,"triggeredDamage",amount,hit,ally:origin.PlayerId!=playerId,provider:provider);
            }
            foreach(var hit in battle.Hits)
            {
                decimal known=0,allies=0;
                if(hit.DamageOwners.Count==0)Damage(hit,null);
                else foreach(var share in hit.DamageOwners)
                {
                    Damage(hit,share);
                    if(hit.TriggerShares==null || share.PlayerId.Length==0)continue;
                    known+=share.Amount;
                    if(share.PlayerId!=playerId)allies+=share.Amount;
                }
                if(!exactDefinitions)continue;
                if(hit.TriggerShares is {} triggers)
                    foreach(var part in triggers)
                        if(part.PlayerId==playerId)
                        {
                            // Intersect the two shares on this hit, before merging plays or battles.
                            decimal? fromAllies=known>0 && known==hit.Blocked+hit.HpLoss?part.Amount*allies/known:null;
                            Credit(part.Source,part.PlayId,"triggeredDamage",part.Amount,hit,extra:new(fromAllies));
                        }
                foreach(var bonus in hit.Contributions.Where(c=>c.PlayerId==playerId))
                    Credit(CardSource(battle,playerId,bonus.Source),bonus.PlayId,"bonus",bonus.Amount,hit,hit.PlayerId!=playerId,instance:bonus.SourceInstanceId);
            }
            // Older reports can have totals without individual settlements.
            // Only the uncovered amount belongs to an unknown play.
            var totals=battle.Entries.Where(e=>e.PlayerId==playerId && e.Metric=="damage" ||
                exactDefinitions && (e.PlayerId==playerId && e.Metric=="bonus" ||
                    e.Metric=="triggeredDamage" && e.Trigger.Length>0 &&
                    (e.TriggerPlayerId.Length==0?e.PlayerId:e.TriggerPlayerId)==playerId &&
                    (e.PlayerId!=playerId || CardSource(battle,playerId,e.Source)!=e.Trigger)));
            foreach(var group in totals.GroupBy(e=>(Id:e.Metric switch
                {
                    "triggeredDamage"=>e.Trigger,
                    "bonus"=>CardSource(battle,playerId,e.Source),
                    _=>e.Source
                },e.Metric)))
            {
                decimal remaining=EffectMetrics.Uncovered(group.Sum(e=>e.Amount),covered.GetValueOrDefault(group.Key));
                if(remaining>0)Credit(group.Key.Id,"",group.Key.Metric,remaining,null);
            }
            if(battle.ExhaustCaptureVersion==0 || battle.JoinedMidCombat)
                foreach(var row in seen) row.ExhaustKnown=false;
            foreach(var row in seen)row.SourceIndices[battle]=Resolve;
        }
        var result=rows.Values.ToList();
        foreach(var row in result)row.HistoricalOnly=row.Origin=="deck" && row.Count==0;
        if(exactDefinitions)GroupPermanentCards(result);
        return result;
    }

    private static void GroupPermanentCards(List<DeckCardRow> rows)
    {
        foreach(var model in rows.Where(r=>r.Origin=="deck").GroupBy(r=>(r.CardId,r.SourceMod,r.ExternalModel,r.FromConsole)))
        {
            // A family can include several different terminal faces. Use the
            // earliest compatible grade, even if no copy retains it at range end.
            if(model.Key.ExternalModel)
            {
                var templates=model.SelectMany(r=>r.Visits.Select(v=>v.Face).Append(r))
                    .DistinctBy(CardIdentity.Definition).OrderBy(c=>c.UpgradeLevel)
                    .ThenBy(c=>PermanentDeckIdentity.Enchantment(c).Id.Length>0).ToList();
                foreach(var row in model)
                {
                    var basis=templates.First(c=>PermanentDeckIdentity.SameTemplate(c,row));
                    row.UpgradeFamily=CardIdentity.Definition(basis);
                }
            }
            foreach(var group in model.GroupBy(r=>r.UpgradeFamily))
            {
                if(!group.Any(r=>r.Count>0))continue;
                foreach(var row in group.Where(r=>r.HistoricalOnly && r.LeftDeck==DeckCardRow.Departure.Unknown))
                    row.FamilyOnly=true;
            }
        }
    }
}
