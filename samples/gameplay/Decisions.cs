using System.Numerics;

namespace Showcase.Gameplay;

// A small decision table for the showcase. No scene graph or engine callbacks.
// Coordinates are metres on a flat map. An entry is an event, not proximity.
public enum Intent { Patrol, Follow, GoHome }

public readonly record struct Observation(
    Vector2 Home, Vector2 Agent, Vector2? Player, bool JustEntered = false);

public static class Pursuit
{
    private const float Boundary = 30f;
    private const float Arrival = 1f;

    public static Intent Next(Intent current, Observation frame)
    {
        float FromHome(Vector2 point) => Vector2.Distance(frame.Home, point);

        // A returning agent ignores entry events, including one on arrival.
        if (current == Intent.GoHome)
            return FromHome(frame.Agent) <= Arrival ? Intent.Patrol : Intent.GoHome;

        if (current == Intent.Patrol && !frame.JustEntered)
            return Intent.Patrol;

        if (frame.Player is not Vector2 target)
            return current == Intent.Follow ? Intent.GoHome : Intent.Patrol;

        var furthest = Math.Max(FromHome(frame.Agent), FromHome(target));
        return furthest > Boundary ? Intent.GoHome : Intent.Follow;
    }
}

// Model the world side of a pickup. Storage owns the decision about capacity.
public enum Prompt { Retry, ShowRemainder, Remove }

public readonly record struct Pickup(int Left, Prompt Cue)
{
    public static Pickup AfterDeposit(int offered, int accepted)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(offered);
        if (accepted < 0 || accepted > offered)
            throw new ArgumentOutOfRangeException(nameof(accepted));

        int left = offered - accepted;
        if (left == 0) return new(0, Prompt.Remove);
        return new(left, accepted == 0 ? Prompt.Retry : Prompt.ShowRemainder);
    }
}
