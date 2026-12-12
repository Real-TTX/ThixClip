using MatCloud.Contract;

namespace ThixClip.Web.Business;

/// <summary>
/// Who asks ThixClip's business layer to do something: the person signed in in the browser, or a device (then <see cref="DeviceId"/> and
/// <see cref="App"/> are set). The host makes it at the edge (IClipHost); every function of the business layer takes it and decides with it what is
/// allowed. <see cref="UserId"/> is the host's id of the account: the clips of an account are its own, nobody else sees them, an administrator neither.
/// </summary>
public sealed record ClipActor(long UserId, long? DeviceId = null, string? DeviceName = null, string? App = null)
{
    /// <summary>The name what this actor writes is marked with: the device, or "Web".</summary>
    public string Source => DeviceName ?? WebSource;

    public const string WebSource = "Web";

    /// <summary>The browser of the account, or a device of ThixClip; a device of another app does not touch the clips.</summary>
    public bool MayUseClips => DeviceId is null || App == CloudApps.Clip;
}

/// <summary>The answer of a change in the business layer: what came out of it, or what is wrong (already worded for the person, in German).</summary>
public sealed record Outcome<T>(T? Value, string? Error, string? Field = null, bool NotFound = false)
{
    public bool Ok => Error is null && !NotFound;

    public static Outcome<T> Success(T value) => new(value, null);

    public static Outcome<T> Fail(string error, string? field = null) => new(default, error, field);

    /// <summary>The record does not exist or the actor may not see it: both answer the same (404), so nothing can be probed.</summary>
    public static Outcome<T> Missing() => new(default, null, null, true);
}

/// <summary>An outcome without a value.</summary>
public sealed record Outcome(string? Error, string? Field = null, bool NotFound = false)
{
    public bool Ok => Error is null && !NotFound;

    public static Outcome Success() => new((string?)null);

    public static Outcome Fail(string error, string? field = null) => new(error, field);

    public static Outcome Missing() => new(null, null, true);
}

/// <summary>Raised when an actor asks for something it may not do (a device of another app); the API answers 403 with the message.</summary>
public sealed class NotAllowedException(string message) : Exception(message);
