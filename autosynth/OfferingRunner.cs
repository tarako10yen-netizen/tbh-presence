using System;
using TaskbarHero;
using TaskbarHero.Data;
using TaskbarHero.UI;
using UnityEngine;
using TS;

namespace TbhAutoSynth;

internal sealed class OfferingRunner
{
    internal enum TickResult { InProgress, Done }

    private enum Step { Recipe, AutoFill, Trigger, Restore, Finished }

    private const int MaxRecipeAttempts = 8;

    private Step _step;
    private int _recipeAttempts;
    private int _restoreAttempts;
    private int _offerings;
    private float _phaseEnteredAt;
    private bool _recipeSwitched;

    internal int LastOfferings { get; private set; }

    private static float PhaseBudgetSeconds()
        => Math.Max(1, AutoSynthPlugin.MaxOfferingOperationsPerCycle)
           * (AutoSynthPlugin.AfterFillDelay + AutoSynthPlugin.AfterSynthDelay + 2f) + 15f;

    internal void BeginPhase()
    {
        ClearState();
        _phaseEnteredAt = Time.unscaledTime;
    }

    internal void ResetSession()
    {
        ClearState();
        LastOfferings = 0;
    }

    private void ClearState()
    {
        _step = Step.Recipe;
        _recipeAttempts = 0;
        _restoreAttempts = 0;
        _offerings = 0;
        _recipeSwitched = false;
    }

    internal TickResult Tick(UI_Cube cube, bool loud, out float nextDelay)
    {
        nextDelay = AutoSynthPlugin.AfterFillDelay;

        if (Time.unscaledTime - _phaseEnteredAt >= PhaseBudgetSeconds() && _step != Step.Restore)
        {
            AutoSynthPlugin.Logger.LogWarning($"offering phase: timed out (operations={_offerings}) — restoring Synthesis");
            _step = Step.Restore;
        }

        try
        {
            switch (_step)
            {
                case Step.Recipe:   return TickRecipe(loud, ref nextDelay);
                case Step.AutoFill: return TickAutoFill(cube, loud, ref nextDelay);
                case Step.Trigger:  return TickTrigger(cube, loud, ref nextDelay);
                default:            return TickRestore(loud, ref nextDelay);
            }
        }
        catch (Exception e)
        {
            AutoSynthPlugin.Logger.LogError($"offering tick failed: {e}");
            _step = Step.Restore;
            return TickResult.InProgress;
        }
    }

    // 1. レシピを「祈願」へ切り替え
    private TickResult TickRecipe(bool loud, ref float nextDelay)
    {
        if (AutoSynthPlugin.MaxOfferingOperationsPerCycle <= 0)
            return Finish(loud);

        _recipeAttempts++;
        if (_recipeAttempts == 1)
        {
            OpenRecipeDropdown();
            return TickResult.InProgress;
        }

        if (GameInterop.TrySelectMainRecipe(ERecipeType.OFFERING, out string detail))
        {
            _recipeSwitched = true;
            CloseRecipeDropdown();
            _step = Step.AutoFill;
            return TickResult.InProgress;
        }

        if (_recipeAttempts >= MaxRecipeAttempts)
        {
            AutoSynthPlugin.Logger.LogWarning($"offering phase: {detail} — giving up");
            return Finish(loud);
        }

        OpenRecipeDropdown();
        return TickResult.InProgress;
    }

    // 2. 「自動入力」ボタン (1) を押す
    private TickResult TickAutoFill(UI_Cube cube, bool loud, ref float nextDelay)
    {
        if (_offerings >= AutoSynthPlugin.MaxOfferingOperationsPerCycle)
        {
            _step = Step.Restore;
            return TickResult.InProgress;
        }

        var autoFillBtn = FindAutoFillButton(cube);
        if (autoFillBtn == null || !autoFillBtn.gameObject.activeInHierarchy ||
            (autoFillBtn is ToggleButton toggleBtn && !GameInterop.IsOn(toggleBtn)))
        {
            AutoSynthPlugin.Logger.LogInfo("offering: 自動入力ボタンが押せないため終了します");
            _step = Step.Restore;
            return TickResult.InProgress;
        }

        GameInterop.Click(autoFillBtn, "offering auto-fill", loud);
        _step = Step.Trigger;
        nextDelay = AutoSynthPlugin.AfterFillDelay;
        return TickResult.InProgress;
    }

    // 3. 実行ボタン (2) を押す
    private TickResult TickTrigger(UI_Cube cube, bool loud, ref float nextDelay)
    {
        // 自動入力後にスロットが埋まっていなければ（コイン切れ等）終了
        if (GameInterop.CubeFilledCount(cube, out _) <= 0)
        {
            AutoSynthPlugin.Logger.LogInfo("offering: 投入アイテムがないため終了します");
            _step = Step.Restore;
            return TickResult.InProgress;
        }

        var trig = cube.toggleButton_Trigger;
        if (trig == null || !trig.gameObject.activeInHierarchy || !GameInterop.IsOn(trig))
        {
            AutoSynthPlugin.Logger.LogWarning("offering: 実行ボタンが押せない状態（ゴールド不足など）のため終了します");
            _step = Step.Restore;
            return TickResult.InProgress;
        }

        GameInterop.Click(trig, "offering trigger", loud);
        _offerings++;
        AutoSynthPlugin.Logger.LogInfo($"offering: {_offerings} / {AutoSynthPlugin.MaxOfferingOperationsPerCycle} 回目実行");

        if (_offerings >= AutoSynthPlugin.MaxOfferingOperationsPerCycle)
            _step = Step.Restore;
        else
            _step = Step.AutoFill;

        nextDelay = AutoSynthPlugin.AfterSynthDelay;
        return TickResult.InProgress;
    }

    // 4. 元の「合成」レシピへ戻す
    private TickResult TickRestore(bool loud, ref float nextDelay)
    {
        if (!_recipeSwitched) return Finish(loud);

        _restoreAttempts++;
        if (_restoreAttempts == 1)
        {
            OpenRecipeDropdown();
            return TickResult.InProgress;
        }

        if (GameInterop.TrySelectMainRecipe(ERecipeType.SYNTHESIS, out _) || _restoreAttempts >= MaxRecipeAttempts)
        {
            CloseRecipeDropdown();
            _recipeSwitched = false;
            return Finish(loud);
        }

        OpenRecipeDropdown();
        return TickResult.InProgress;
    }

    // UI_Cube配下から「自動入力」ボタンを取得
    private static ButtonBase FindAutoFillButton(UI_Cube cube)
    {
        if (cube == null) return null;
        foreach (var btn in cube.GetComponentsInChildren<ButtonBase>(false))
        {
            if (btn == null || !btn.gameObject.activeInHierarchy) continue;
            string name = btn.name;
            if (name.IndexOf("Auto", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Fill", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return btn;
            }
        }
        return null;
    }

    private static void OpenRecipeDropdown()
    {
        var cube = UnityEngine.Object.FindObjectOfType<UI_Cube>(true);
        if (cube != null)
            GameInterop.OpenComboBox(cube.m_mainRecipeToggleBtn, "main recipe dropdown (open)");
    }

    private static void CloseRecipeDropdown()
    {
        var cube = UnityEngine.Object.FindObjectOfType<UI_Cube>(true);
        if (cube != null)
            GameInterop.CloseComboBox(cube.m_mainRecipeToggleBtn, "main recipe dropdown (close)");
    }

    private TickResult Finish(bool loud)
    {
        LastOfferings = _offerings;
        _step = Step.Finished;
        if (loud || _offerings > 0)
            AutoSynthPlugin.Logger.LogInfo($"offering phase done: {_offerings} operation(s)");
        return TickResult.Done;
    }

    internal void Dump()
    {
        AutoSynthPlugin.Logger.LogInfo(
            $"dump: autoOffering={AutoSynthPlugin.AutoOffering} " +
            $"maxOperations={AutoSynthPlugin.MaxOfferingOperationsPerCycle}");
    }
}
