using Showcase.Gameplay;
using System.Numerics;
using static Showcase.Gameplay.Intent;

// Two traces followed by edge cases. A failed expectation exits non-zero.
int passed = 0;
void Check<T>(string label, T actual, T expected) where T : notnull
{
    if (!EqualityComparer<T>.Default.Equals(actual, expected))
        throw new InvalidOperationException($"{label}: expected {expected}, got {actual}");
    passed++;
}

Console.WriteLine("Pursuit  | agent / player (m from home on the same axis)");
var state = Patrol;
void Step(float agent, float player, bool entered, Intent expected)
{
    var observation = new Observation(Vector2.Zero, new(agent, 0), new Vector2(player, 0), entered);
    state = Pursuit.Next(state, observation);
    Check($"At {agent}, {player}", state, expected);
    Console.WriteLine($"{agent,3} / {player,-3} | {state}");
}

Step(5, 18, true, Follow);     // The player enters a moving 15 m trigger.
Step(7, 25, false, Follow);    // Outside that trigger, still inside the home boundary.
Step(20, 32, true, GoHome);   // Only 12 m apart, but the player left the territory.
Step(12, 29, false, GoHome);
Step(10, 21, true, GoHome);   // Re-entry cannot cancel a return.
Step(1, 12, false, Patrol);
Step(2, 12, false, Patrol);   // Overlap by itself is not a new entry.

Console.WriteLine("Pickup   | offered / accepted / left");
int onGround = 5;
void Deposit(int accepted, Pickup expected)
{
    var next = Pickup.AfterDeposit(onGround, accepted);
    Check("Pickup result", next, expected);
    Check("Quantity conserved", next.Left + accepted, onGround);
    Console.WriteLine($"{onGround,3} / {accepted} / {next.Left} | {next.Cue}");
    onGround = next.Left;
}
Deposit(2, new(3, Prompt.ShowRemainder));
Deposit(0, new(3, Prompt.Retry));
Deposit(3, new(0, Prompt.Remove));

// A second spawn point away from the origin catches world/local mix-ups.
var frame = new Observation(new(100, 100), new(110, 100), new Vector2(118, 124));
Check("Exactly 30 m", Pursuit.Next(Follow, frame), Follow);
Check("Agent crossed", Pursuit.Next(Follow, frame with { Agent = new(131, 100) }), GoHome);
Check("Target lost", Pursuit.Next(Follow, frame with { Player = null }), GoHome);
Check("Still outside", Pursuit.Next(GoHome, frame with { Agent = new(101.1f, 100) }), GoHome);
Check("At arrival", Pursuit.Next(GoHome, frame with { Agent = new(101, 100), JustEntered = true }), Patrol);
Check("New spawn", Pursuit.Next(Patrol, frame), Patrol);

foreach (var (offered, taken) in new[] { (0, 0), (2, -1), (2, 3) })
{
    try
    {
        Pickup.AfterDeposit(offered, taken);
        throw new InvalidOperationException("Invalid quantity accepted");
    }
    catch (ArgumentOutOfRangeException) { passed++; }
}

Console.WriteLine($"PASS: {passed} checks");
