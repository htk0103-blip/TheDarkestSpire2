using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  위치 변경 버튼 (턴 종료 버튼 오른쪽) — 요청/수락 방식
//  버튼 상태 (위에서부터 우선)
//   [n번 요청 수락] 다른 플레이어(n번 자리)가 나에게 요청함 → 누르면 수락, 자리 교환
//   [요청 취소]     내가 보낸 요청이 대기 중 → 누르면 요청 취소
//   [취소]          대상 선택 중 → 누르면 선택 취소
//   [위치 변경]     누르면 대상 선택 시작
//  대상 선택: 다른 플레이어 캐릭터 클릭 → 그 플레이어에게 요청 전송
//             마우스가 올라간 다른 플레이어에게 노란 테두리 강조 (아군에게 방어도 줄 때와 같은 표시)
//             내 캐릭터 클릭 / [취소] / 마우스 오른쪽 클릭 → 선택 취소
//  요청 가능 조건: 카드를 낼 수 있는 상태(플레이어 턴, 턴 종료 전), 에너지 1 이상,
//                  살아 있는 다른 플레이어가 있음
//  수락 가능 조건: 카드를 낼 수 있는 상태 (턴 종료를 이미 눌렀다면 불가)
//  에너지 1은 수락될 때 요청한 플레이어에게서 소모
//  요청은 동시에 1개만: 다른 두 사람 사이의 요청이 대기 중이면 [위치 변경] 글자가 빨간색, 누를 수 없음
// ============================================================================
[HarmonyPatch(typeof(NCombatUi), nameof(NCombatUi.Activate))]
public static class PositionSwapButton
{
    const string ButtonName = "TDS_PositionSwapButton";
    const string OverlayName = "TDS_PositionSwapOverlay";
    const string TextNormal = "위치\n변경";
    const string TextSelecting = "취소";
    const string TextCancelRequest = "요청\n취소";

    static readonly Color ColorNormal = Colors.White;
    static readonly Color ColorSelecting = new(1f, 0.85f, 0.3f);
    static readonly Color ColorWaiting = new(0.7f, 0.8f, 1f);
    static readonly Color ColorAccept = new(0.5f, 1f, 0.5f);
    static readonly Color ColorBlockedText = new(1f, 0.2f, 0.2f); // 다른 사람 요청 대기 중 (글자색)

    enum Mode { Normal, Selecting, WaitingForAccept, CanAccept }

    static NCombatUi? _ui;
    static Button? _button;
    static Control? _overlay;
    static bool _selecting;
    static Mode _mode;
    static Player? _incomingFrom; // 수락 대상 (요청 보낸 플레이어)
    static NCreature? _hovered;   // 대상 선택 중 강조 표시 중인 캐릭터

    static void Postfix(NCombatUi __instance)
    {
        if (!MultiplayerMode.Active) return; // 모드 꺼짐(1~3인): 위치 변경 버튼 없음
        if (__instance.GetNodeOrNull(ButtonName) != null) return;
        _ui = __instance;
        _selecting = false;

        var button = new Button
        {
            Name = ButtonName,
            Text = TextNormal,
            CustomMinimumSize = new Vector2(96f, 72f),
            FocusMode = Control.FocusModeEnum.None,
            ZIndex = 5,
        };
        button.AddThemeFontSizeOverride("font_size", 20);
        button.Pressed += OnButtonPressed;
        __instance.AddChild(button);
        _button = button;

        // 매 프레임: 버튼 위치(턴 종료 버튼 오른쪽)와 상태 갱신
        var tree = __instance.GetTree();
        Action onFrame = OnFrame;
        tree.ProcessFrame += onFrame;
        button.TreeExiting += () =>
        {
            tree.ProcessFrame -= onFrame;
            EndSelect();
            _button = null;
            _ui = null;
        };
    }

    // ------------------------------------------------------------------ 상태 판정
    static Player? GetMe()
    {
        var room = NCombatRoom.Instance;
        return room == null ? null : LocalContext.GetMe(room.CreatureNodes.Select(n => n.Entity))?.Player;
    }

    /// <summary>카드를 낼 수 있는 상태 (플레이어 턴, 카드 사용 중 아님, 턴 종료 전)</summary>
    static bool CanAct(Player? me)
    {
        if (me == null || _ui == null || NCombatRoom.Instance == null) return false;
        if (!CombatManager.Instance.IsInProgress || !me.Creature.IsAlive) return false;
        var hand = _ui.Hand;
        if (hand == null || hand.InCardPlay || hand.CurrentMode != NPlayerHand.Mode.Play) return false;
        return !CombatManager.Instance.IsPlayerReadyToEndTurn(me);
    }

    /// <summary>위치 변경 요청을 보낼 수 있는지</summary>
    static bool CanRequest(Player? me)
    {
        if (!CanAct(me)) return false;
        if ((me!.PlayerCombatState?.Energy ?? 0) < PositionSwapRequests.EnergyCost) return false;
        var myCreature = me.Creature;
        return NCombatRoom.Instance!.CreatureNodes.Any(n => n.Entity.IsPlayer && n.Entity != myCreature && n.Entity.IsAlive);
    }

    static void OnFrame()
    {
        if (_button == null || _ui == null || !GodotObject.IsInstanceValid(_button)) return;
        UpdatePosition();

        var me = GetMe();
        bool canAct = CanAct(me);
        _incomingFrom = me != null ? PositionSwapRequests.GetIncoming(me) : null;
        var outgoing = me != null ? PositionSwapRequests.GetOutgoing(me) : null;

        if (_incomingFrom != null && canAct)
        {
            if (_selecting) EndSelect();
            SetMode(Mode.CanAccept, $"{PlayerPositions.GetLiving(_incomingFrom)}번 요청\n수락", ColorAccept, enabled: true);
        }
        else if (outgoing != null)
        {
            if (_selecting) EndSelect();
            SetMode(Mode.WaitingForAccept, TextCancelRequest, ColorWaiting, enabled: canAct);
        }
        else if (me != null && PositionSwapRequests.BlockedFor(me))
        {
            if (_selecting) EndSelect();
            SetMode(Mode.Normal, TextNormal, ColorNormal, enabled: false, textColor: ColorBlockedText);
        }
        else if (_selecting)
        {
            if (!CanRequest(me)) { EndSelect(); SetMode(Mode.Normal, TextNormal, ColorNormal, enabled: false); }
            else
            {
                SetMode(Mode.Selecting, TextSelecting, ColorSelecting, enabled: true);
                UpdateHover();
            }
        }
        else
        {
            SetMode(Mode.Normal, TextNormal, ColorNormal, enabled: CanRequest(me));
        }
    }

    static void SetMode(Mode mode, string text, Color color, bool enabled, Color? textColor = null)
    {
        _mode = mode;
        if (_button!.Text != text) _button.Text = text;
        _button.Modulate = color;
        _button.Disabled = !enabled;
        SetTextColor(_button, textColor);
    }

    /// <summary>버튼 글자색 지정 (null = 원래 색). 누를 수 없는 상태의 글자색도 같이</summary>
    public static void SetTextColor(Button button, Color? color)
    {
        string[] names = { "font_color", "font_disabled_color", "font_hover_color", "font_pressed_color" };
        foreach (var name in names)
        {
            if (color is { } c) button.AddThemeColorOverride(name, c);
            else if (button.HasThemeColorOverride(name)) button.RemoveThemeColorOverride(name);
        }
    }

    static void UpdatePosition()
    {
        var endTurn = _ui!.EndTurnButton;
        if (endTurn == null || !GodotObject.IsInstanceValid(endTurn)) return;
        Rect2 r = endTurn.GetGlobalRect();
        float screenRight = _ui.GetViewportRect().Size.X;
        float x = Math.Min(r.End.X + 8f, screenRight - _button!.Size.X - 4f);
        float y = r.Position.Y + r.Size.Y * 0.5f - _button.Size.Y * 0.5f;
        _button.GlobalPosition = new Vector2(x, y);
        _button.Visible = endTurn.IsVisibleInTree();
    }

    // ------------------------------------------------------------------ 버튼 클릭
    static void OnButtonPressed()
    {
        var me = GetMe();
        if (me == null) return;
        var sync = RunManager.Instance.ActionQueueSynchronizer;

        switch (_mode)
        {
            case Mode.CanAccept:
                if (_incomingFrom != null)
                    sync.RequestEnqueue(new PositionSwapAcceptAction(me, _incomingFrom.NetId));
                break;
            case Mode.WaitingForAccept:
                sync.RequestEnqueue(new PositionSwapCancelAction(me));
                break;
            case Mode.Selecting:
                EndSelect();
                break;
            case Mode.Normal:
                if (CanRequest(me) && !PositionSwapRequests.BlockedFor(me)) StartSelect();
                break;
        }
    }

    // ------------------------------------------------------------------ 대상 선택
    static void StartSelect()
    {
        if (_ui == null || _button == null) return;
        _selecting = true;

        // 화면 전체를 덮는 투명 영역: 클릭 위치의 캐릭터를 찾는 용도
        var overlay = new Control { Name = OverlayName, MouseFilter = Control.MouseFilterEnum.Stop };
        overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        overlay.GuiInput += OnOverlayInput;
        _ui.AddChild(overlay);
        _ui.MoveChild(_button, _ui.GetChildCount() - 1); // 버튼은 투명 영역 위에 (다시 눌러 취소 가능)
        _overlay = overlay;
    }

    // 마우스가 올라간 다른 플레이어(살아 있는)에게 강조 테두리, 벗어나면 끔
    static void UpdateHover()
    {
        var under = FindPlayerUnderMouse();
        if (under != null && (LocalContext.IsMe(under.Entity) || !under.Entity.IsAlive)) under = null;
        if (under == _hovered) return;
        SetHover(null);
        if (under != null) { under.ShowSingleSelectReticle(); _hovered = under; }
    }

    static void SetHover(NCreature? node)
    {
        if (_hovered != null && GodotObject.IsInstanceValid(_hovered)) _hovered.HideSingleSelectReticle();
        _hovered = node;
    }

    static void EndSelect()
    {
        SetHover(null);
        _selecting = false;
        if (_overlay != null && GodotObject.IsInstanceValid(_overlay)) _overlay.QueueFree();
        _overlay = null;
    }

    static void OnOverlayInput(InputEvent e)
    {
        if (e is not InputEventMouseButton mb || mb.Pressed) return;
        _overlay?.AcceptEvent();

        if (mb.ButtonIndex == MouseButton.Right) { EndSelect(); return; }
        if (mb.ButtonIndex != MouseButton.Left) return;

        var clicked = FindPlayerUnderMouse();
        if (clicked == null) return; // 빈 곳 클릭: 선택 모드 유지

        if (LocalContext.IsMe(clicked.Entity)) { EndSelect(); return; } // 내 캐릭터: 취소

        var me = GetMe();
        if (clicked.Entity.IsAlive && CanRequest(me) && clicked.Entity.Player != null)
        {
            RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(
                new PositionSwapRequestAction(me!, clicked.Entity.Player.NetId));
        }
        EndSelect();
    }

    static NCreature? FindPlayerUnderMouse()
    {
        var room = NCombatRoom.Instance;
        if (room == null) return null;
        return room.CreatureNodes.FirstOrDefault(n =>
            GodotObject.IsInstanceValid(n) && n.Entity.IsPlayer
            && n.Hitbox.GetGlobalRect().HasPoint(n.Hitbox.GetGlobalMousePosition()));
    }
}
