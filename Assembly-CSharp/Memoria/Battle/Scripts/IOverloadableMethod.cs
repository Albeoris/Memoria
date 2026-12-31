using Memoria.Data;
using System;
using UnityEngine;

namespace Memoria
{
    public interface IOverloadUnitCheckPointScript
    {
        /// <summary>Update the current state of a unit based on its HP (typically handles the LowHP status)</summary>
        public BattleStatus UpdatePointStatus(BattleUnit unit);
    }

    public interface IOverloadPlayerUIScript
    {
        /// <summary>Update some of the UI aspects in the menus</summary>
        public Result UpdatePointStatus(PLAYER player);

        public class Result
        {
            public Color ColorHP;
            public Color ColorMP;
            public Color ColorMagicStone;
        }
    }

    public interface IOverloadOnBattleInitScript
    {
        /// <summary>Run a code at battle initialisation time, right after the BattleUnits have all been initialised</summary>
        public void OnBattleInit();
    }

    public interface IOverloadOnBattleScriptStartScript
    {
        /// <summary>Run a code before any battle script, right after the SA features "WhenBattleScriptStart" (typically handles killing frozen targets)</summary>
        /// <returns>Whether the battle script should be skipped directly to "BattleScriptEnd"</returns>
        public Boolean OnBattleScriptStart(BattleCalculator calc);
    }

    public interface IOverloadOnBattleScriptEndScript
    {
        /// <summary>Run a code at the end of a battle script, at the end of SBattleCalculator.CalcResult(v)</summary>
        public void OnBattleScriptEnd(BattleCalculator v);
    }

    public interface IOverloadOnCommandRunScript
    {
        /// <summary>Run a code when a command starts (typically handles killing acting characters with Heat)</summary>
        /// <returns>Whether the command should be canceled</returns>
        public Boolean OnCommandRun(BattleCommand cmd);
    }

    public interface IOverloadOnGameOverScript
    {
        /// <summary>Run a code in a Game Over situation (typically handles Eiko's automatic Rebirth Flame)</summary>
        /// <param name="dyingPC">The player character for which the situation just changed (KO, petrified...)</param>
        /// <returns>Whether the game over should be canceled</returns>
        public Boolean OnGameOver(FF9StateBattleSystem state, BattleUnit dyingPC);
    }

    public interface IOverloadOnFleeScript
    {
        /// <summary>Run a code when successfully fleeing, either with an ability or with the bumper buttons (typically handles gil loss when fleeing with an ability)</summary>
        public void OnFlee(FF9StateGlobal state);
    }

    public interface IOverloadDamageModifierScript
    {
        /// <summary>The effect of increasing/decreasing DamageModifierCount</summary>
        public void OnDamageModifierChange(BattleCalculator v, Int32 previousValue, Int32 bonus);

        /// <summary>The effect of drastically reducing damage (typically a physical attack under Mini)</summary>
        public void OnDamageDrasticReduction(BattleCalculator v);

        /// <summary>The last modifications applied to target HPDamage, between WhenBattleScriptEnd and WhenEffectDone</summary>
        public void OnDamageFinalChanges(BattleCalculator v);
    }

    public interface IOverloadVABattleScript
    {
        /// <summary>Called to initialize the voice acting battle script (subscribe to BattleVoice events there)</summary>
        public void Initialize();
    }

    public interface IOverloadInputScript
    {
        /// <summary>Override a button for the current frame. The game reads each (control, edge) at most once per frame.
        /// Edge is 0 (held), 1 (pressed) or -1 (released). Held directions also drive movement and menu navigation.</summary>
        /// <returns>The button's state, or null to keep the game's reading</returns>
        public Boolean? OverrideInput(Control control, Int32 edge);

        /// <summary>Right-click still triggers Cancel while AllowGameMouse is true. Use OverrideInput to block it.</summary>
        /// <returns>Whether the mouse can hover and click the UI</returns>
        public Boolean AllowUIMouse();

        /// <returns>Whether mouse clicks can confirm or move the player</returns>
        public Boolean AllowGameMouse();

        /// <returns>Whether a mod overlay owns menu input, including navigation, hotkeys and mouse clicks.</returns>
        public Boolean IsOverlayFocused();
    }

    public interface IOverloadInputAxisScript : IOverloadInputScript
    {
        /// <summary>Optionally supply the movement and navigation stick once per frame, with positive Y pointing up.</summary>
        /// <returns>A vector with components in [-1, 1] instead of held directions, or null to use the normal button overrides.
        /// Vector2.zero suppresses physical movement.</returns>
        public Vector2? OverrideAxis();
    }
}
