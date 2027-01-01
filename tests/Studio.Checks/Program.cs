using PresenceStudio.Core;

string? supplied = Environment.GetEnvironmentVariable("STUDIO_TEST_ID");
if (args is ["--live"])
{
    if (string.IsNullOrWhiteSpace(supplied)) throw new InvalidOperationException("Set STUDIO_TEST_ID for live testing.");
    await using var session = new Session();
    try
    {
        Presence test = new() { ApplicationId = supplied, Name = "Presence Studio", Details = "Testing a presence" };
        await session.ApplyAsync(test);
        Console.WriteLine($"Discord acknowledged set. Live = {session.Live}");
        await Task.Delay(2400);
        await session.ApplyAsync(test with { Details = "Finishing a test" });
        Console.WriteLine($"Discord acknowledged update. Live = {session.Live}");
        await Task.Delay(2400);
    }
    finally
    {
        await session.StopAsync();
        Console.WriteLine("Clear and disconnect completed.");
    }
    return;
}
Console.WriteLine("Local checks only.");
