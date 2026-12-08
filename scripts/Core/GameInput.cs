using Godot;

namespace CozyTrash;

/// <summary>
/// Input action names plus default bindings. Defaults are only added when an action
/// has no events, so anything you set up in Project Settings > Input Map wins.
/// </summary>
public static class GameInput
{
    public const string Forward = "move_forward";
    public const string Back = "move_back";
    public const string Left = "move_left";
    public const string Right = "move_right";
    public const string Jump = "jump";
    public const string Sprint = "sprint";
    public const string Grab = "grab";
    public const string Throw = "throw";
    public const string Interact = "interact";
    public const string Pause = "pause";

    public static void Register()
    {
        Keys(Forward, Key.W, Key.Up);
        Keys(Back, Key.S, Key.Down);
        Keys(Left, Key.A, Key.Left);
        Keys(Right, Key.D, Key.Right);
        Keys(Jump, Key.Space);
        Keys(Sprint, Key.Shift);
        Keys(Interact, Key.E, Key.F);
        Keys(Pause, Key.Escape, Key.Tab);
        Mouse(Grab, MouseButton.Left);
        Mouse(Throw, MouseButton.Right);
    }

    static bool Prepare(string action)
    {
        if (!InputMap.HasAction(action))
            InputMap.AddAction(action);
        return InputMap.ActionGetEvents(action).Count == 0;
    }

    static void Keys(string action, params Key[] keys)
    {
        if (!Prepare(action)) return;
        foreach (var k in keys)
            InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = k });
    }

    static void Mouse(string action, MouseButton button)
    {
        if (!Prepare(action)) return;
        InputMap.ActionAddEvent(action, new InputEventMouseButton { ButtonIndex = button });
    }
}
