using BaseLib.Abstracts;
using BaseLib.Utils;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  지식의 악마 - 지식의 저주 선택지 (모두 유물 획득)
//  - 원래 선택지(분해·정신 오염·나태·쇠퇴)는 나오지 않음
//  - 플레이어마다 아래 목록 중 무작위 3장을 보여 주고, 고른 카드의 유물을 얻음
//    · 이미 가진 유물, 조건이 안 맞는 유물(새로운 계약 = 불타는 피/어두운 피가 없으면)은 빠짐
//    · 무작위는 모든 PC에서 같은 결과 (MonsterPatterns.SeededRandom)
//  - 그림은 임시: 유물은 IconSource의 원본 유물 그림, 카드는 '분해' 카드 그림
//    → 나중에 그림을 정하면 IconSource / PortraitPath만 바꾸면 됨
//  - 이름·설명은 코드 안에 있음 (Build만으로 반영). 한국어 외 언어는 영어
//  - '전투 시작 시' 효과는 유물을 얻는 즉시 그 전투에도 한 번 발동 (KnowledgeRelic.AfterObtained)
//  - 새 유물을 추가하려면: 유물 클래스 + 선택지 카드 클래스를 만들고 KnowledgeChoices.All에 한 줄 추가
// ============================================================================

/// <summary>지식의 저주 선택지 목록과 무작위 뽑기</summary>
public static class KnowledgeChoices
{
    public const int OfferCount = 3;

    /// <summary>선택지 카드 전체 (순서 = 표의 번호 순서)</summary>
    public static IReadOnlyList<IKnowledgeChoiceCard> All => new IKnowledgeChoiceCard[]
    {
        ModelDb.Card<StrongBodyChoice>(),            // 1 강력한 몸
        ModelDb.Card<AgileBodyChoice>(),             // 2 민첩한 몸
        ModelDb.Card<BloodFlaskChoice>(),            // 3 성배병
        ModelDb.Card<DemonEyeChoice>(),              // 4 악마의 눈
        ModelDb.Card<FalseBlessingChoice>(),         // 5 거짓된 축복
        ModelDb.Card<EnduranceTrialChoice>(),        // 6 인내하는 자의 시련
        ModelDb.Card<DemonStrengthChoice>(),         // 7 악마의 힘
        ModelDb.Card<GentleDeathChoice>(),           // 8 완만한 죽음
        ModelDb.Card<GreedBrandChoice>(),            // 9 탐욕자의 낙인
        ModelDb.Card<DemonHeartbeatChoice>(),        // 10 악마의 고동
        ModelDb.Card<NewContractChoice>(),           // 11 새로운 계약
    };

    /// <summary>
    /// 이 플레이어에게 보여 줄 선택지 (최대 3장, 모든 PC에서 같은 결과)
    /// - 새로운 계약: 무작위 후보에서 빠지고, 아이언클래드에게는 항상 2번째 자리에 고정
    ///   (불타는 피/어두운 피가 없거나 이미 가졌으면 고정하지 않고 무작위 3장)
    /// </summary>
    public static List<CardModel> PickFor(MonsterModel demon, Player player)
    {
        var newContract = ModelDb.Card<NewContractChoice>();
        bool fixNewContract = player.Character is Ironclad && CanOffer(newContract, player);

        var pool = All
            .Where(choice => choice is not NewContractChoice && CanOffer(choice, player))
            .Select(choice => (CardModel)choice)
            .ToList();

        // 앞에서부터 하나씩 무작위로 골라 자리 바꾸기 (섞기)
        int randomCount = Math.Min(fixNewContract ? OfferCount - 1 : OfferCount, pool.Count);
        for (int i = 0; i < randomCount; i++)
        {
            ulong random = MonsterPatterns.SeededRandom(demon, player.NetId * 16UL + (ulong)i);
            int j = i + (int)(random % (ulong)(pool.Count - i));
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }

        var picked = pool.Take(randomCount).ToList();
        if (fixNewContract) picked.Insert(Math.Min(1, picked.Count), newContract); // 2번째 자리
        return picked;
    }

    static bool CanOffer(IKnowledgeChoiceCard choice, Player player) =>
        player.GetRelicById(choice.Relic.Id) == null && choice.Relic.CanOffer(player);
}

// 지식의 저주: 원래 선택지 대신 위 목록에서 뽑은 카드를 보여 줌
[HarmonyPatch(typeof(KnowledgeDemon), "ChooseCurse")]
public static class KnowledgeChoices_ChooseCursePatch
{
    static bool Prefix(KnowledgeDemon __instance, Creature target, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true;
        __result = Choose(__instance, target);
        return false;
    }

    static async Task Choose(KnowledgeDemon demon, Creature target)
    {
        var player = target.Player;
        var combat = demon.CombatState;
        if (target.IsDead || player == null || combat == null) return;

        var cards = KnowledgeChoices.PickFor(demon, player)
            .Select(card => combat.CreateCard(card, player))
            .ToList();
        if (cards.Count == 0) return;

        MainFile.Logger.Info($"[지식의 저주] {player.NetId}: {string.Join(", ", cards.Select(c => c.Id.Entry))}");
        var chosen = await CardSelectCmd.FromChooseACardScreen(new BlockingPlayerChoiceContext(), cards, player);
        if (chosen is KnowledgeDemon.IChoosable choosable)
        {
            await choosable.OnChosen();
        }
    }
}

// ============================================================================
//  선택지 카드 (고르면 그 유물을 얻음)
// ============================================================================
public interface IKnowledgeChoiceCard
{
    KnowledgeRelic Relic { get; }
}

[Pool(typeof(StatusCardPool))]
public abstract class KnowledgeChoiceCard<TRelic> : CustomCardModel, KnowledgeDemon.IChoosable, IKnowledgeChoiceCard
    where TRelic : KnowledgeRelic
{
    protected KnowledgeChoiceCard() : base(-1, CardType.Status, CardRarity.Status, TargetType.None, false)
    {
    }

    public KnowledgeRelic Relic => ModelDb.Relic<TRelic>();

    public override int MaxUpgradeLevel => 0;
    public override bool CanBeGeneratedInCombat => false;

    // 임시 카드 그림: '분해' 카드
    public override string PortraitPath => ModelDb.Card<Disintegration>().PortraitPath;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => HoverTipFactory.FromRelic<TRelic>();

    public override List<(string, string)>? Localization => KnowledgeRelic.IsKorean
        ? new CardLoc(Relic.KoTitle, "[gold]유물 획득[/gold]\n" + Relic.KoDescription)
        : new CardLoc(Relic.EnTitle, "[gold]Obtain Relic[/gold]\n" + Relic.EnDescription);

    public async Task OnChosen()
    {
        await RelicCmd.Obtain<TRelic>(Owner);
    }
}

public sealed class StrongBodyChoice : KnowledgeChoiceCard<StrongBody> { }
public sealed class AgileBodyChoice : KnowledgeChoiceCard<AgileBody> { }
public sealed class BloodFlaskChoice : KnowledgeChoiceCard<BloodFlask> { }
public sealed class DemonEyeChoice : KnowledgeChoiceCard<DemonEye> { }
public sealed class FalseBlessingChoice : KnowledgeChoiceCard<FalseBlessing> { }
public sealed class EnduranceTrialChoice : KnowledgeChoiceCard<EnduranceTrial> { }
public sealed class DemonStrengthChoice : KnowledgeChoiceCard<DemonStrength> { }
public sealed class GentleDeathChoice : KnowledgeChoiceCard<GentleDeath> { }
public sealed class GreedBrandChoice : KnowledgeChoiceCard<GreedBrand> { }
public sealed class DemonHeartbeatChoice : KnowledgeChoiceCard<DemonHeartbeat> { }
public sealed class NewContractChoice : KnowledgeChoiceCard<NewContract> { }

// ============================================================================
//  유물 공통
//  - 희귀도 '이벤트' → 상자·상점·보상에서 무작위로 나오지 않음
// ============================================================================
[Pool(typeof(EventRelicPool))]
public abstract class KnowledgeRelic : CustomRelicModel
{
    public static bool IsKorean => LocManager.Instance?.Language == "kor";

    public abstract string KoTitle { get; }
    public abstract string KoDescription { get; }
    public abstract string EnTitle { get; }
    public abstract string EnDescription { get; }

    /// <summary>임시 그림으로 쓸 원본 유물</summary>
    protected abstract RelicModel IconSource { get; }

    /// <summary>이 플레이어에게 선택지로 보여 줄 수 있는지 (기본: 항상)</summary>
    public virtual bool CanOffer(Player player) => true;

    public override RelicRarity Rarity => RelicRarity.Event;
    public override bool IsAllowedInShops => false;
    protected override string IconBaseName => IconSource.Id.Entry.ToLowerInvariant();

    public override List<(string, string)>? Localization => IsKorean
        ? new RelicLoc(KoTitle, KoDescription, "")
        : new RelicLoc(EnTitle, EnDescription, "");

    protected Creature Me => Owner.Creature;

    /// <summary>전투 시작 시 효과 (전투 중에 유물을 얻으면 얻는 즉시 한 번 발동)</summary>
    protected virtual Task OnCombatStart(CombatRoom room) => Task.CompletedTask;

    /// <summary>유물을 얻는 순간의 효과 (최대 체력 변화 등)</summary>
    protected virtual Task OnObtained() => Task.CompletedTask;

    public sealed override async Task AfterRoomEntered(AbstractRoom room)
    {
        if (room is CombatRoom combatRoom) await OnCombatStart(combatRoom);
    }

    public sealed override async Task AfterObtained()
    {
        await OnObtained();
        // 전투 중에 얻었으면 '전투 시작 시' 효과도 지금 발동
        if (CombatManager.Instance.IsInProgress && Owner.RunState.CurrentRoom is CombatRoom combatRoom && !Me.IsDead)
        {
            await OnCombatStart(combatRoom);
        }
    }

    /// <summary>최대 체력의 몇 %인지 (소수점 버림, 최소 1)</summary>
    protected int PercentOfMaxHp(decimal percent) => (int)Math.Max(1m, Math.Floor(Me.MaxHp * percent / 100m));

    protected Task ApplyToMe<T>(decimal amount) where T : PowerModel =>
        PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), Me, amount, Me, null);

    protected Task LoseMaxHpPercent(decimal percent) =>
        CreatureCmd.LoseMaxHp(new ThrowingPlayerChoiceContext(), Me, PercentOfMaxHp(percent), null);

    /// <summary>체력 잃기 (방어도 무시)</summary>
    protected Task LoseHp(PlayerChoiceContext choiceContext, decimal amount) =>
        CreatureCmd.Damage(choiceContext, Me, amount, ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
}

// 1. 강력한 몸: 전투 시작시 힘을 3 얻고 민첩을 2 잃습니다.
public sealed class StrongBody : KnowledgeRelic
{
    public override string KoTitle => "강력한 몸";
    public override string KoDescription => "전투 시작시 [gold]힘[/gold]을 3 얻고 [gold]민첩[/gold]을 2 잃습니다.";
    public override string EnTitle => "Strong Body";
    public override string EnDescription => "At the start of each combat, gain 3 [gold]Strength[/gold] and lose 2 [gold]Dexterity[/gold].";
    protected override RelicModel IconSource => ModelDb.Relic<Vajra>();

    protected override async Task OnCombatStart(CombatRoom room)
    {
        Flash();
        await ApplyToMe<StrengthPower>(3m);
        await ApplyToMe<DexterityPower>(-2m);
    }
}

// 2. 민첩한 몸: 전투 시작시 민첩을 2 얻고 힘을 3 잃습니다.
public sealed class AgileBody : KnowledgeRelic
{
    public override string KoTitle => "민첩한 몸";
    public override string KoDescription => "전투 시작시 [gold]민첩[/gold]을 2 얻고 [gold]힘[/gold]을 3 잃습니다.";
    public override string EnTitle => "Agile Body";
    public override string EnDescription => "At the start of each combat, gain 2 [gold]Dexterity[/gold] and lose 3 [gold]Strength[/gold].";
    protected override RelicModel IconSource => ModelDb.Relic<OddlySmoothStone>();

    protected override async Task OnCombatStart(CombatRoom room)
    {
        Flash();
        await ApplyToMe<DexterityPower>(2m);
        await ApplyToMe<StrengthPower>(-3m);
    }
}

// 3. 성배병: 최대 체력을 10% 잃습니다. 피포션을 2개 획득합니다.
public sealed class BloodFlask : KnowledgeRelic
{
    public override string KoTitle => "성배병";
    public override string KoDescription => "최대 체력을 10% 잃습니다. [gold]피 포션[/gold]을 2개 획득합니다.";
    public override string EnTitle => "Grail Flask";
    public override string EnDescription => "Lose 10% of your Max HP. Obtain 2 [gold]Blood Potions[/gold].";
    protected override RelicModel IconSource => ModelDb.Relic<BloodVial>();

    protected override async Task OnObtained()
    {
        await LoseMaxHpPercent(10m);
        await PotionCmd.TryToProcure<BloodPotion>(Owner);
        await PotionCmd.TryToProcure<BloodPotion>(Owner);
    }
}

// 4. 악마의 눈: 턴 시작시 10퍼센트 확률로 힘을 2 얻고 체력을 1 잃습니다.
public sealed class DemonEye : KnowledgeRelic
{
    public override string KoTitle => "악마의 눈";
    public override string KoDescription => "턴 시작시 10% 확률로 [gold]힘[/gold]을 2 얻고 체력을 1 잃습니다.";
    public override string EnTitle => "Demon's Eye";
    public override string EnDescription => "At the start of your turn, 10% chance to gain 2 [gold]Strength[/gold] and lose 1 HP.";
    protected override RelicModel IconSource => ModelDb.Relic<GlassEye>();

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player != Owner || Me.IsDead) return;
        // 게임 난수(모든 PC에서 같은 순서로 사용됨)
        if (Owner.RunState.Rng.Niche.NextFloat() >= 0.1f) return;
        Flash();
        await ApplyToMe<StrengthPower>(2m);
        await LoseHp(choiceContext, 1m);
    }
}

// 5. 거짓된 축복: 최대 체력이 30% 증가합니다. 휴식할 때마다 최대 체력이 10% 감소합니다.
public sealed class FalseBlessing : KnowledgeRelic
{
    public override string KoTitle => "거짓된 축복";
    public override string KoDescription => "최대 체력이 30% 증가합니다. [gold]휴식[/gold]할 때마다 최대 체력이 10% 감소합니다.";
    public override string EnTitle => "False Blessing";
    public override string EnDescription => "Raise your Max HP by 30%. Whenever you [gold]Rest[/gold], lose 10% of your Max HP.";
    protected override RelicModel IconSource => ModelDb.Relic<BlessedAntler>();

    protected override async Task OnObtained()
    {
        await CreatureCmd.GainMaxHp(Me, PercentOfMaxHp(30m));
    }

    public override async Task AfterRestSiteHeal(Player player, bool isMimicked)
    {
        if (player != Owner) return;
        Flash();
        await LoseMaxHpPercent(10m);
    }
}

// 6. 인내하는 자의 시련: 전투에서 피해를 받지 않았다면 최대 체력을 5 획득합니다.
//    (전투 중 체력이 한 번이라도 줄면 '피해를 받은 것'으로 봄. 방어도로 다 막으면 받지 않은 것)
public sealed class EnduranceTrial : KnowledgeRelic
{
    bool _hurtThisCombat;

    public override string KoTitle => "인내하는 자의 시련";
    public override string KoDescription => "전투에서 피해를 받지 않았다면 최대 체력을 5 획득합니다.";
    public override string EnTitle => "Trial of the Enduring";
    public override string EnDescription => "If you take no damage during a combat, raise your Max HP by 5.";
    protected override RelicModel IconSource => ModelDb.Relic<ToughBandages>();

    protected override Task OnCombatStart(CombatRoom room)
    {
        _hurtThisCombat = false;
        return Task.CompletedTask;
    }

    public override Task AfterCurrentHpChanged(Creature creature, decimal delta)
    {
        if (creature == Me && delta < 0m && CombatManager.Instance.IsInProgress) _hurtThisCombat = true;
        return Task.CompletedTask;
    }

    public override async Task AfterCombatVictory(CombatRoom room)
    {
        if (_hurtThisCombat || Me.IsDead) return;
        Flash();
        await CreatureCmd.GainMaxHp(Me, 5m);
    }
}

// 7. 악마의 힘: 보스와의 전투 시작시 모든 아군이 힘을 3 획득하고 보스가 힘을 3 획득합니다.
public sealed class DemonStrength : KnowledgeRelic
{
    public override string KoTitle => "악마의 힘";
    public override string KoDescription => "보스와의 전투 시작시 모든 아군이 [gold]힘[/gold]을 3 획득하고 보스가 [gold]힘[/gold]을 3 획득합니다.";
    public override string EnTitle => "Demon's Strength";
    public override string EnDescription => "At the start of Boss combats, ALL allies gain 3 [gold]Strength[/gold] and the Boss gains 3 [gold]Strength[/gold].";
    protected override RelicModel IconSource => ModelDb.Relic<RedSkull>();

    protected override async Task OnCombatStart(CombatRoom room)
    {
        if (room.RoomType != RoomType.Boss) return;
        var combat = Me.CombatState;
        if (combat == null) return;
        Flash();
        var allies = combat.Players.Select(p => p.Creature).Where(c => c is { IsAlive: true }).ToList();
        var bosses = combat.Enemies.Where(c => c.IsAlive).ToList();
        await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), allies, 3m, Me, null);
        await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), bosses, 3m, Me, null);
    }
}

// 8. 완만한 죽음: 사망시 최대 체력이 20% 감소하고 체력이 10인 상태로 부활합니다. (한 번만)
//    (도마뱀 꼬리처럼 한 번 쓰면 비활성화. 사용 여부는 저장 파일에 남음)
public sealed class GentleDeath : KnowledgeRelic
{
    const int ReviveHp = 10;
    bool _wasUsed;

    public override string KoTitle => "완만한 죽음";
    public override string KoDescription => "사망시 최대 체력이 20% 감소하고 체력이 10인 상태로 부활합니다 (한 번만).";
    public override string EnTitle => "Gradual Death";
    public override string EnDescription => "When you would die, lose 20% of your Max HP and revive with 10 HP instead (works once).";
    protected override RelicModel IconSource => ModelDb.Relic<LizardTail>();

    public override bool IsUsedUp => _wasUsed;

    [SavedProperty]
    public bool WasUsed
    {
        get => _wasUsed;
        set
        {
            AssertMutable();
            _wasUsed = value;
            if (IsUsedUp) Status = RelicStatus.Disabled;
        }
    }

    public override bool ShouldDieLate(Creature creature)
    {
        if (creature != Me) return true;
        return WasUsed;
    }

    public override async Task AfterPreventingDeath(Creature creature)
    {
        Flash();
        WasUsed = true;
        await LoseMaxHpPercent(20m);
        await CreatureCmd.Heal(creature, ReviveHp);
    }
}

// 9. 탐욕자의 낙인: 획득 골드량이 50% 증가합니다. 턴 시작시 체력을 1 잃습니다.
public sealed class GreedBrand : KnowledgeRelic
{
    public override string KoTitle => "탐욕자의 낙인";
    public override string KoDescription => "획득 골드량이 50% 증가합니다. 턴 시작시 체력을 1 잃습니다.";
    public override string EnTitle => "Brand of Greed";
    public override string EnDescription => "Gain 50% more Gold. At the start of your turn, lose 1 HP.";
    protected override RelicModel IconSource => ModelDb.Relic<SealOfGold>();

    public override decimal ModifyGoldGained(Player player, decimal amount) =>
        player == Owner && amount > 0m ? amount * 1.5m : amount;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player != Owner || Me.IsDead) return;
        Flash();
        await LoseHp(choiceContext, 1m);
    }
}

// 10. 악마의 고동: 최대 체력을 20% 잃습니다. 전투 시작시 인공물을 1 획득합니다.
public sealed class DemonHeartbeat : KnowledgeRelic
{
    public override string KoTitle => "악마의 고동";
    public override string KoDescription => "최대 체력을 20% 잃습니다. 전투 시작시 [gold]인공물[/gold]을 1 획득합니다.";
    public override string EnTitle => "Demon's Heartbeat";
    public override string EnDescription => "Lose 20% of your Max HP. At the start of each combat, gain 1 [gold]Artifact[/gold].";
    protected override RelicModel IconSource => ModelDb.Relic<BeatingRemnant>();

    protected override async Task OnObtained()
    {
        await LoseMaxHpPercent(20m);
    }

    protected override async Task OnCombatStart(CombatRoom room)
    {
        Flash();
        await ApplyToMe<ArtifactPower>(1m);
    }
}

// 11. 새로운 계약: 불타는 피 또는 어두운 피를 대체합니다. 최대 체력이 50% 감소합니다. 전투 시작시 힘을 10, 민첩을 10 얻습니다.
//     (아이언클래드에게만, 2번째 선택지로 고정. 불타는 피나 어두운 피가 있어야 함 → KnowledgeChoices.PickFor)
public sealed class NewContract : KnowledgeRelic
{
    public override string KoTitle => "새로운 계약";
    public override string KoDescription => "[gold]불타는 피[/gold] 또는 [gold]어두운 피[/gold]를 대체합니다. 최대 체력이 50% 감소합니다. 전투 시작시 [gold]힘[/gold]을 10, [gold]민첩[/gold]을 10 얻습니다.";
    public override string EnTitle => "New Contract";
    public override string EnDescription => "Replaces [gold]Burning Blood[/gold] or [gold]Black Blood[/gold]. Lose 50% of your Max HP. At the start of each combat, gain 10 [gold]Strength[/gold] and 10 [gold]Dexterity[/gold].";
    protected override RelicModel IconSource => ModelDb.Relic<BlackBlood>();

    public override bool CanOffer(Player player) =>
        player.GetRelic<BurningBlood>() != null || player.GetRelic<BlackBlood>() != null;

    protected override async Task OnObtained()
    {
        RelicModel? old = Owner.GetRelic<BlackBlood>() ?? (RelicModel?)Owner.GetRelic<BurningBlood>();
        if (old != null) await RelicCmd.Remove(old);
        await LoseMaxHpPercent(50m);
        NoVakuu.RemoveFromLaterActs(Owner.RunState);
    }

    // 다음 막에 들어갈 때도 한 번 더 확인 (막의 방 구성이 그때 정해지는 경우 대비)
    public override Task BeforeActEntered()
    {
        NoVakuu.RemoveFromAct(Owner.RunState, Owner.RunState.CurrentActIndex);
        return Task.CompletedTask;
    }

    protected override async Task OnCombatStart(CombatRoom room)
    {
        Flash();
        await ApplyToMe<StrengthPower>(10m);
        await ApplyToMe<DexterityPower>(10m);
    }
}

// ============================================================================
//  새로운 계약을 가진 플레이어가 한 명이라도 있으면 이후 막에서 바쿠(Vakuu)가 나오지 않음
//  - 각 막의 고대의 존재는 런 시작 때 미리 정해져 있음 → 바쿠로 정해진 막이 있으면 다른 고대의 존재로 바꿈
//  - 대신 나올 후보: 그 막에서 원래 나올 수 있던 고대의 존재 중 바쿠·다른 막에 이미 정해진 것 제외
//  - 무작위는 게임 난수 (모든 PC에서 같은 순서로 실행되므로 같은 결과). 바뀐 결과는 저장 파일에 남음
// ============================================================================
public static class NoVakuu
{
    static readonly AccessTools.FieldRef<ActModel, RoomSet> Rooms = AccessTools.FieldRefAccess<ActModel, RoomSet>("_rooms");
    static readonly AccessTools.FieldRef<RoomSet, AncientEventModel?> AncientOf = AccessTools.FieldRefAccess<RoomSet, AncientEventModel?>("_ancient");
    static readonly AccessTools.FieldRef<ActModel, List<AncientEventModel>?> SharedAncients =
        AccessTools.FieldRefAccess<ActModel, List<AncientEventModel>?>("_sharedAncientSubset");

    /// <summary>지금 막 다음의 모든 막에서 바쿠를 뺌</summary>
    public static void RemoveFromLaterActs(IRunState runState)
    {
        for (int i = runState.CurrentActIndex + 1; i < runState.Acts.Count; i++)
        {
            RemoveFromAct(runState, i);
        }
    }

    public static void RemoveFromAct(IRunState runState, int actIndex)
    {
        if (actIndex < 0 || actIndex >= runState.Acts.Count) return;
        var act = runState.Acts[actIndex];
        var rooms = Rooms(act);
        if (rooms == null || AncientOf(rooms) is not Vakuu) return;

        var usedElsewhere = runState.Acts
            .Where(a => a != act)
            .Select(a => Rooms(a) is { } r ? AncientOf(r)?.Id : null)
            .Where(id => id != null)
            .ToHashSet();
        var candidates = act.GetUnlockedAncients(runState.UnlockState)
            .Concat(SharedAncients(act) ?? new List<AncientEventModel>())
            .Where(a => a is not Vakuu && !usedElsewhere.Contains(a.Id))
            .DistinctBy(a => a.Id)
            .ToList();
        if (candidates.Count == 0)
        {
            MainFile.Logger.Error($"[바쿠 제외] {actIndex + 1}막에 대신 나올 고대의 존재가 없음 → 바쿠 유지");
            return;
        }

        var replacement = runState.Rng.Niche.NextItem(candidates)!;
        AncientOf(rooms) = replacement;
        MainFile.Logger.Info($"[바쿠 제외] {actIndex + 1}막 고대의 존재: VAKUU → {replacement.Id.Entry}");
    }
}
