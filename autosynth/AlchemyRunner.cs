using System;
using TaskbarHero;
using TaskbarHero.Data;
using TaskbarHero.UI;
using TS;
using UnityEngine;

namespace TbhAutoSynth;

// 既存の Alchemy フラグ (AutoAlchemy) を流用して「腐食 (CORROSION)」を実行する:
// 1. キューブを開く (Plugin側で実施済み)
// 2. 腐食タブ (ERecipeType.CORROSION) へ切り替え
// 3. 「連続」トグル (_autoTriggerToggle) を ON にする
// 4. 腐食実行ボタン (toggleButton_Trigger) をクリック
internal sealed class AlchemyRunner
{
    internal enum TickResult { InProgress, Done }
    private enum Step { Recipe, SelectAll, EnableContinuous, Trigger, Settle, Restore, Finished }

    private const int MaxRecipeAttempts = 8;

    private Step _step;
    private int _recipeAttempts;
    private int _restoreAttempts;
    private bool _recipeSwitched;
    private int _selectAllAttempts;
    private int _corrodedThisCycle;
    private float _phaseEnteredAt;
    private float _triggeredAt;
    private bool _confirmClicked;

    internal int LastAlchemized { get; private set; }

    internal void BeginPhase()
    {
        ClearState();
        _phaseEnteredAt = Time.unscaledTime;
    }

    internal void ResetSession()
    {
        ClearState();
        LastAlchemized = 0;
    }

    private void ClearState()
    {
        _step = Step.Recipe;
        _recipeAttempts = 0;
        _restoreAttempts = 0;
        _recipeSwitched = false;
        _selectAllAttempts = 0;
        _corrodedThisCycle = 0;
        _triggeredAt = 0f;       // ← 念のため追記
        _confirmClicked = false; // ← 念のため追記
    }

    internal TickResult Tick(UI_Cube cube, bool loud, out float nextDelay)
    {
        nextDelay = Math.Max(0.5f, AutoSynthPlugin.AfterFillDelay);

        if (Time.unscaledTime - _phaseEnteredAt >= 180f)
        {
            AutoSynthPlugin.Logger.LogWarning($"corrosion phase: timed out at step={_step}");
            return Finish(loud);
        }

        try
        {
            switch (_step)
            {
                case Step.Recipe:
                    return TickRecipe(loud, ref nextDelay);
                case Step.SelectAll:
                    return TickSelectAll(cube, loud, ref nextDelay);
                case Step.EnableContinuous:
                    return TickEnableContinuous(cube, loud, ref nextDelay);
                case Step.Trigger:
                    return TickTrigger(cube, loud, ref nextDelay);
                case Step.Settle:
                    return TickSettle(cube, loud, ref nextDelay);
                case Step.Restore:
                    return TickRestore(loud, ref nextDelay);
                default:
                    return Finish(loud);
            }
        }
        catch (Exception e)
        {
            AutoSynthPlugin.Logger.LogError($"corrosion tick failed: {e}");
            return Finish(loud);
        }
    }

    private TickResult TickRecipe(bool loud, ref float nextDelay)
    {
        _recipeAttempts++;
        if (_recipeAttempts == 1)
        {
            OpenRecipeDropdown();
            nextDelay = AutoSynthPlugin.AfterFillDelay;
            return TickResult.InProgress;
        }

        string detail;
        if (GameInterop.TrySelectMainRecipe(ERecipeType.CORROSION, out detail))
        {
            AutoSynthPlugin.Logger.LogInfo("corrosion phase: " + detail);
            _recipeSwitched = true;
            CloseRecipeDropdown();
            _step = Step.SelectAll;
            nextDelay = AutoSynthPlugin.AfterFillDelay;
            return TickResult.InProgress;
        }

        if (detail != null && detail.IndexOf("locked", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            AutoSynthPlugin.Logger.LogWarning("corrosion phase: " + detail + " — skipping");
            return Finish(loud);
        }

        if (_recipeAttempts >= MaxRecipeAttempts)
        {
            AutoSynthPlugin.Logger.LogWarning($"corrosion phase: {detail} — giving up for this cycle");
            GameInterop.DumpMainRecipes();
            return Finish(loud);
        }

        OpenRecipeDropdown();
        nextDelay = AutoSynthPlugin.AfterFillDelay;
        return TickResult.InProgress;
    }

    private TickResult TickSelectAll(UI_Cube cube, bool loud, ref float nextDelay)
    {
        if (cube == null || cube._autoFillCategoryComboBoxButton == null || !cube._autoFillCategoryComboBoxButton.gameObject.activeInHierarchy)
        {
            _step = Step.EnableContinuous;
            return TickResult.InProgress;
        }

        _selectAllAttempts++;
        if (_selectAllAttempts == 1)
        {
            GameInterop.OpenComboBox(cube._autoFillCategoryComboBoxButton, "autofill category (open)");
            nextDelay = AutoSynthPlugin.AfterFillDelay;
            return TickResult.InProgress;
        }

        if (GameInterop.TrySelectAutoFillAll(loud) || _selectAllAttempts >= 4)
        {
            GameInterop.CloseComboBox(cube._autoFillCategoryComboBoxButton, "autofill category (close)");
            _step = Step.EnableContinuous;
            nextDelay = AutoSynthPlugin.AfterFillDelay;
            return TickResult.InProgress;
        }

        GameInterop.OpenComboBox(cube._autoFillCategoryComboBoxButton, "autofill category (open)");
        nextDelay = AutoSynthPlugin.AfterFillDelay;
        return TickResult.InProgress;
    }
    
    private TickResult TickEnableContinuous(UI_Cube cube, bool loud, ref float nextDelay)
    {
    if (cube == null) return Finish(loud);

    var toggle = cube._autoTriggerToggle;
    var twoState = toggle != null ? toggle._button : null;

    if (twoState != null && twoState.gameObject.activeInHierarchy)
    {
        // _onObject が非アクティブ、または _offObject がアクティブなら「単発(OFF)」と判定してクリックする
        bool isOn = (twoState._onObject != null && twoState._onObject.activeSelf)
                 || (twoState._offObject != null && !twoState._offObject.activeSelf);

        if (!isOn)
        {
            GameInterop.Click(twoState, "continuous toggle", loud);
        }
        else if (loud)
        {
            AutoSynthPlugin.Logger.LogInfo("corrosion phase: continuous toggle is already ON");
        }
    }
    else
    {
        AutoSynthPlugin.Logger.LogWarning("corrosion phase: _autoTriggerToggle or _button not found or inactive");
    }

    _step = Step.Trigger;
    nextDelay = AutoSynthPlugin.AfterFillDelay;
    return TickResult.InProgress;
    }

    private TickResult TickTrigger(UI_Cube cube, bool loud, ref float nextDelay)
    {
    if (cube == null) return Finish(loud);

    // ★追加：キューブのスロットに入っているアイテム数を確認（0個ならトリガーを押さずにRestoreへ進む）
    int filled = GameInterop.CubeFilledCount(cube, out _);
    if (filled <= 0)
    {
        AutoSynthPlugin.Logger.LogInfo("corrosion phase: 0 items in cube, skipping trigger and restoring synthesis");
        _step = Step.Restore;
        nextDelay = 0.2f;
        return TickResult.InProgress;
    }

    AutoSynthPlugin.Logger.LogInfo("corrosion phase: starting continuous corrosion");
    GameInterop.Click(cube.toggleButton_Trigger, "corrosion trigger", loud);
    _corrodedThisCycle++;
    _triggeredAt = Time.unscaledTime;
    _confirmClicked = false;
    _step = Step.Settle;
    nextDelay = 1.0f;
    return TickResult.InProgress;
    }

    private TickResult TickSettle(UI_Cube cube, bool loud, ref float nextDelay)
    {
    if (cube == null) return Finish(loud);

    var popup = cube._autoTriggerResultPopup;
    var root = popup != null ? popup._rootObject : null;
    bool popupVisible = root != null && root.activeInHierarchy;

    if (popupVisible)
    {
        if (!_confirmClicked && popup._confirmButton != null)
        {
            GameInterop.Click(popup._confirmButton, "corrosion result confirm", loud);
            _confirmClicked = true;
        }
        nextDelay = 0.5f;
        return TickResult.InProgress;
    }

    // 確認ボタンを押した後にポップアップが閉じたら完了
    if (_confirmClicked)
    {
        if (loud) AutoSynthPlugin.Logger.LogInfo("corrosion phase: result confirmed and closed");
        _step = Step.Restore;
        return TickResult.InProgress;
    }

    // 対象アイテムが0個で結果ポップアップが出なかった場合のフォールバック（4秒待機）
    if (Time.unscaledTime - _triggeredAt >= 4.0f)
    {
        var progress = cube._autoSynthesisProgress;
        bool running = progress != null && progress.gameObject.activeInHierarchy;
        if (!running)
        {
            if (loud) AutoSynthPlugin.Logger.LogInfo("corrosion phase: no items to corrode, cancelling and moving on");
            GameInterop.Click(cube.toggleButton_Trigger, "corrosion cancel", loud);
            _step = Step.Restore;
            nextDelay = AutoSynthPlugin.AfterFillDelay;
            return TickResult.InProgress;
        }
    }

    nextDelay = 0.5f;
    return TickResult.InProgress;
    }

    private TickResult TickRestore(bool loud, ref float nextDelay)
    {
    if (!_recipeSwitched)
        return Finish(loud);

    _restoreAttempts++;
    if (_restoreAttempts == 1)
    {
        OpenRecipeDropdown();
        nextDelay = AutoSynthPlugin.AfterFillDelay;
        return TickResult.InProgress;
    }

    string detail;
    if (GameInterop.TrySelectMainRecipe(ERecipeType.SYNTHESIS, out detail))
    {
        AutoSynthPlugin.Logger.LogInfo("corrosion phase: restored " + detail);
        CloseRecipeDropdown();
        return Finish(loud);
    }

    if (_restoreAttempts >= MaxRecipeAttempts)
    {
        AutoSynthPlugin.Logger.LogWarning($"corrosion phase: failed to restore SYNTHESIS ({detail})");
        CloseRecipeDropdown();
        return Finish(loud);
    }

    OpenRecipeDropdown();
    nextDelay = AutoSynthPlugin.AfterFillDelay;
    return TickResult.InProgress;
    }
    
    private static ComboBoxButton MainRecipeCombo()
    {
        var cube = UnityEngine.Object.FindObjectOfType<UI_Cube>(true);
        return cube != null ? cube.m_mainRecipeToggleBtn : null;
    }

    private static void CloseRecipeDropdown()
    {
        GameInterop.CloseComboBox(MainRecipeCombo(), "main recipe dropdown (close)");
    }

    private static void OpenRecipeDropdown()
    {
        GameInterop.OpenComboBox(MainRecipeCombo(), "main recipe dropdown (open)");
    }

    private TickResult Finish(bool loud)
    {
        LastAlchemized = _corrodedThisCycle;
        _step = Step.Finished;
        if (loud || _corrodedThisCycle > 0)
            AutoSynthPlugin.Logger.LogInfo($"corrosion phase done (triggered={_corrodedThisCycle})");
        return TickResult.Done;
    }

    internal void Dump()
    {
        GameInterop.DumpMainRecipes();
    }
}
