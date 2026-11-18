using System.Security.Cryptography;
using System.Text;

namespace MoneroShameList;

/// <summary>
/// In-memory brakes for the two things anyone can post to on this site: the admin sign-in and
/// the public submit form. On 2026-11-16 a scanner posted the sign-in 136 times and the submit
/// form 29 times with nothing to slow it down. Only counts and times are kept, nothing about
/// the visitor.
/// </summary>
public static class FloodBrake
{
    public const int FailedSignInsPer10Minutes = 8;
    public const int SubmissionsPerHour = 10;
    public const int MaxPendingSubmissions = 200;

    private static readonly object Sync = new();
    private static readonly Queue<DateTime> SignInFailures = new();
    private static readonly Queue<DateTime> Submissions = new();

    public static bool SignInPaused()
    {
        lock (Sync)
        {
            Drop(SignInFailures, TimeSpan.FromMinutes(10));
            return SignInFailures.Count >= FailedSignInsPer10Minutes;
        }
    }

    public static void NoteFailedSignIn()
    {
        lock (Sync)
        {
            SignInFailures.Enqueue(DateTime.UtcNow);
        }
    }

    /// <summary>Takes one of this hour's submission slots; false when they are used up.</summary>
    public static bool TakeSubmissionSlot()
    {
        lock (Sync)
        {
            Drop(Submissions, TimeSpan.FromHours(1));
            if (Submissions.Count >= SubmissionsPerHour)
            {
                return false;
            }

            Submissions.Enqueue(DateTime.UtcNow);
            return true;
        }
    }

    /// <summary>Compares two secrets without leaking where they differ; an empty expected value never matches.</summary>
    public static bool Matches(string? expected, string? given)
    {
        if (string.IsNullOrEmpty(expected))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
            SHA256.HashData(Encoding.UTF8.GetBytes(given ?? string.Empty)));
    }

    private static void Drop(Queue<DateTime> q, TimeSpan window)
    {
        var now = DateTime.UtcNow;
        while (q.Count > 0 && now - q.Peek() >= window)
        {
            q.Dequeue();
        }
    }
}
