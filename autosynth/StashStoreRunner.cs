using System;
using TaskbarHero;
using TaskbarHero.UI;
using UnityEngine;

namespace TbhAutoSynth;

// 倉庫を開き -> マテリアル専用タブを選択 -> 手持ちのマテリアルを一括収納 -> 閉じる
internal sealed class StashStoreRunner
{
    internal enum TickResult { InProgress, Done }
    private enum Step { OpenStash, SelectMaterialTab, StoreItems, CloseStash, Finished }

    private Step _step;
    private int _attempts;
    private float _phaseEnteredAt;
    private UI_RemakeStash _stash;

    internal int LastStored { get; private set; }

    internal void BeginPhase()
    {
        ClearState();
        _phaseEnteredAt = Time.unscaledTime;
    }

    internal void ResetSession()
    {
        ClearState();
        LastStored = 0;
    }

    private void ClearState()
    {
        _step = Step.OpenStash;
        _attempts = 0;
        _stash = null;
    }

    internal TickResult Tick(bool loud, out float nextDelay)
    {
        nextDelay = Math.Max(0.5f, AutoSynthPlugin.AfterFillDelay);

        if (Time.unscaledTime - _phaseEnteredAt >= 30f)
        {
            AutoSynthPlugin.Logger.LogWarning($"stash phase: timed out at step={_step}");
            return Finish(loud);
        }

        try
        {
            switch (_step)
            {
                case Step.OpenStash:
                    return TickOpenStash(loud, ref nextDelay);
                case Step.SelectMaterialTab:
                    return TickSelectMaterialTab(loud, ref nextDelay);
                case Step.StoreItems:
                    return TickStoreItems(loud, ref nextDelay);
                case Step.CloseStash:
                    return TickCloseStash(loud, ref nextDelay);
                default:
                    return Finish(loud);
            }
        }
        catch (Exception e)
        {
            AutoSynthPlugin.Logger.LogError($"stash tick failed: {e}");
            return Finish(loud);
        }
    }

    private UI_RemakeStash FindStash()
    {
        if (_stash == null)
            _stash = UnityEngine.Object.FindObjectOfType<UI_RemakeStash>(true);
        return _stash;
    }

    private static bool IsStashOpen(UI_RemakeStash stash)
    {
        return stash != null && stash.gameObject.activeInHierarchy;
    }

    private TickResult TickOpenStash(bool loud, ref float nextDelay)
    {
        var stash = FindStash();
        if (IsStashOpen(stash))
        {
            _attempts = 0;
            _step = Step.SelectMaterialTab;
            nextDelay = 0.5f;
            return TickResult.InProgress;
        }

        _attempts++;
        if (_attempts > 5)
        {
            AutoSynthPlugin.Logger.LogWarning("stash phase: could not open stash panel — skipping");
            return Finish(loud);
        }

        var toggle = GameInterop.FindMenuToggle("Stash");
        if (toggle != null)
        {
            GameInterop.Click(toggle, "menu Stash", loud);
        }
        nextDelay = Math.Max(1.0f, AutoSynthPlugin.AfterFillDelay);
        return TickResult.InProgress;
    }

    private TickResult TickSelectMaterialTab(bool loud, ref float nextDelay)
    {
        var stash = FindStash();
        if (!IsStashOpen(stash))
        {
            _step = Step.OpenStash;
            return TickResult.InProgress;
        }

        var tabBtn = stash._materialStashTabButton;
        if (tabBtn != null && tabBtn.m_button != null && tabBtn.m_button.onClick != null)
        {
            tabBtn.m_button.onClick.Invoke();
            if (loud) AutoSynthPlugin.Logger.LogInfo("stash phase: selected material stash tab");
        }
        else
        {
            AutoSynthPlugin.Logger.LogWarning("stash phase: _materialStashTabButton not found");
        }

        _step = Step.StoreItems;
        nextDelay = Math.Max(0.75f, AutoSynthPlugin.AfterFillDelay);
        return TickResult.InProgress;
    }

    private TickResult TickStoreItems(bool loud, ref float nextDelay)
    {
        var stash = FindStash();
        if (!IsStashOpen(stash))
        {
            _step = Step.CloseStash;
            return TickResult.InProgress;
        }

        var moveBtn = stash.toggleButton_InventoryToStash;
        if (moveBtn != null)
        {
            GameInterop.Click(moveBtn, "toggleButton_InventoryToStash", loud);
            LastStored++;
            if (loud) AutoSynthPlugin.Logger.LogInfo("stash phase: moved inventory materials to stash");
        }
        else
        {
            AutoSynthPlugin.Logger.LogWarning("stash phase: toggleButton_InventoryToStash not found");
        }

        _step = Step.CloseStash;
        nextDelay = Math.Max(0.75f, AutoSynthPlugin.AfterFillDelay);
        return TickResult.InProgress;
    }

    private TickResult TickCloseStash(bool loud, ref float nextDelay)
    {
        var stash = FindStash();
        if (IsStashOpen(stash) && stash.button_Close != null && stash.button_Close.onClick != null)
        {
            stash.button_Close.onClick.Invoke();
            if (loud) AutoSynthPlugin.Logger.LogInfo("stash phase: closed stash");
        }
        return Finish(loud);
    }

    private TickResult Finish(bool loud)
    {
        _step = Step.Finished;
        return TickResult.Done;
    }
}
