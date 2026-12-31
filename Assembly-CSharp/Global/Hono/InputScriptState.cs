using Memoria;
using System;
using System.Collections.Generic;
using UnityEngine;

internal enum InputEdge
{
    Released = -1,
    Held = 0,
    Pressed = 1
}

internal sealed class InputScriptState
{
    public readonly IOverloadInputScript Script;
    public Boolean IsOverlayFocused { get; private set; }
    public Boolean AllowUIMouse { get; private set; }
    public Boolean AllowGameMouse { get; private set; }
    public Boolean HasAxisOverride => _axis.HasValue;

    private Int32 _frame = -1;
    private Vector2? _axis;
    private readonly Boolean[] _allowMouseRelease = { true, true };
    private readonly Dictionary<Int32, Boolean?> _buttons = new Dictionary<Int32, Boolean?>();

    public InputScriptState(IOverloadInputScript script)
    {
        Script = script;
    }

    public InputScriptState ForFrame(Int32 frame)
    {
        if (_frame == frame)
            return this;

        _frame = frame;
        _buttons.Clear();
        IsOverlayFocused = Script.IsOverlayFocused();
        AllowUIMouse = Script.AllowUIMouse();
        AllowGameMouse = !IsOverlayFocused && Script.AllowGameMouse();
        // Field movement triggers on release. A press captured by the overlay must not move the player when it closes.
        for (Int32 button = 0; button < _allowMouseRelease.Length; button++)
        {
            if (!AllowGameMouse || (!_allowMouseRelease[button] && UnityXInput.Input.GetMouseButtonDown(button)))
                _allowMouseRelease[button] = AllowGameMouse;
        }
        _axis = (Script as IOverloadInputAxisScript)?.OverrideAxis();
        return this;
    }

    public Boolean AllowMouseRelease(Int32 button)
    {
        return _allowMouseRelease[button];
    }

    public Boolean? GetButton(Control control, InputEdge edge)
    {
        if (edge == InputEdge.Held)
        {
            switch (control)
            {
                case Control.Left:
                    return GetDirection(control, Control.Right, -_axis?.x);
                case Control.Right:
                    return GetDirection(control, Control.Left, _axis?.x);
                case Control.Down:
                    return GetDirection(control, Control.Up, -_axis?.y);
                case Control.Up:
                    return GetDirection(control, Control.Down, _axis?.y);
            }
        }
        return ReadButton(control, edge);
    }

    private Boolean? GetDirection(Control control, Control opposite, Single? axis)
    {
        if (axis.HasValue)
            return axis.Value > Math.Max(0.3f, HonoInputManager.AnalogThreadhold);
        // Do not let the persistent keyboard fallback reintroduce the opposite direction.
        if (ReadButton(opposite, InputEdge.Held) == true)
            return false;
        return ReadButton(control, InputEdge.Held);
    }

    private Boolean? ReadButton(Control control, InputEdge edge)
    {
        Int32 key = (Int32)control * 3 + (Int32)edge;
        if (!_buttons.TryGetValue(key, out Boolean? result))
        {
            result = Script.OverrideInput(control, (Int32)edge);
            _buttons[key] = result;
        }
        return result;
    }

    public Single ResolveAxis(Single value, Boolean horizontal)
    {
        return IsOverlayFocused ? 0f : OverrideAxis(value, horizontal);
    }

    public Single OverrideAxis(Single value, Boolean horizontal)
    {
        if (_axis.HasValue)
            return horizontal ? _axis.Value.x : _axis.Value.y;

        Boolean? negative = ReadButton(horizontal ? Control.Left : Control.Down, InputEdge.Held);
        Boolean? positive = ReadButton(horizontal ? Control.Right : Control.Up, InputEdge.Held);
        if (negative == true)
            return positive == true ? 0f : -1f;
        if (positive == true)
            return 1f;
        if ((negative == false && value < 0f) || (positive == false && value > 0f))
            return 0f;
        return value;
    }

    public Vector2 ResolveAxes(Vector2 value)
    {
        return new Vector2(ResolveAxis(value.x, true), ResolveAxis(value.y, false));
    }
}
