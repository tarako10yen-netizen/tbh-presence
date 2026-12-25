using System;
using TaskbarHero;
using TaskbarHero.Data;
using TaskbarHero.UI;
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
    private enum Step { Recipe, EnableContinuous, Trigger, Settle, Finished }

    private const int MaxRecipeAttempts = 8;

    private Step _step;
    private int _recipeAttempts;
    private int _corrodedThisCycle;
    private float _phaseEnteredAt;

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
        _corrodedThisCycle = 0;
    }

    internal TickResult Tick(UI_Cube cube, bool loud, out float nextDelay)
    {
        nextDelay = Math.Max(0.5f, AutoSynthPlugin.AfterFillDelay);

        if (Time.unscaledTime - _phaseEnteredAt >= 45f)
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
                case Step.EnableContinuous:
                    return TickEnableContinuous(cube, loud, ref nextDelay);
                case Step.Trigger:
                    return TickTrigger(cube, loud, ref nextDelay);
                case Step.Settle:
                    return TickSettle(loud, ref nextDelay);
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
            CloseRecipeDropdown();
            _step = Step.EnableContinuous;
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

    private TickResult TickEnableContinuous(UI_Cube cube, bool loud, ref float nextDelay)
    {
        if (cube == null)
        {
            return Finish(loud);
        }

        var autoToggle = cube._autoTriggerToggle;
        if (autoToggle != null && autoToggle.gameObject.activeInHierarchy)
        {
            // ToggleButtonを継承している場合はIsOnで状態を確認し、OFFならクリックしてONにする
            var tb = autoToggle.TryCast<ToggleButton>();
            if (tb != null)
            {
                if (!GameInterop.IsOn(tb))
                {
                    GameInterop.Click(tb, "continuous toggle (_autoTriggerToggle)", loud);
                }
                else if (loud)
                {
                    AutoSynthPlugin.Logger.LogInfo("corrosion phase: continuous toggle is already ON");
                }
            }
            else
            {
                var btn = autoToggle.TryCast<ButtonBase>();
                if (btn != null)
                    GameInterop.Click(btn, "continuous toggle (_autoTriggerToggle)", loud);
            }
        }
        else
        {
            AutoSynthPlugin.Logger.LogWarning("corrosion phase: _autoTriggerToggle not found or inactive");
        }

        _step = Step.Trigger;
        nextDelay = AutoSynthPlugin.AfterFillDelay;
        return TickResult.InProgress;
    }

    private TickResult TickTrigger(UI_Cube cube, bool loud, ref float nextDelay)
    {
        if (cube == null)
        {
            return Finish(loud);
        }

        AutoSynthPlugin.Logger.LogInfo("corrosion phase: starting continuous corrosion");
        GameInterop.Click(cube.toggleButton_Trigger, "corrosion trigger", loud);
        _corrodedThisCycle++;

        _step = Step.Settle;
        nextDelay = AutoSynthPlugin.AfterSynthDelay;
        return TickResult.InProgress;
    }

    private TickResult TickSettle(bool loud, ref float nextDelay)
    {
        // ゲーム側の「連続」機能で自動腐食が走るため、トリガーを押した後は完了とする
        return Finish(loud);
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
