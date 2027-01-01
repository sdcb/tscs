using TypeScriptCS.Core;

namespace TypeScriptCS.Verify.Core;

internal static class PatternWorkGroupChecks
{
    private static void UpdateMax(ref int target, int value)
    {
        while (true)
        {
            int seen = Volatile.Read(ref target);
            if (value <= seen || Interlocked.CompareExchange(ref target, value, seen) == seen)
            {
                return;
            }
        }
    }

    internal static int Run()
    {
        int checks = 0;

        void Equal<T>(T expected, T actual, string name)
        {
            checks++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
            }
        }

        void True(bool condition, string name)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false");
            }
        }

        void Throws<TException>(Action action, string name) where TException : Exception
        {
            checks++;
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }
            throw new InvalidOperationException($"{name}: expected exception was not thrown");
        }

        void ThrowsSame<TException>(Action action, TException expected, string name) where TException : Exception
        {
            checks++;
            try
            {
                action();
            }
            catch (TException ex) when (ReferenceEquals(ex, expected))
            {
                return;
            }
            throw new InvalidOperationException($"{name}: expected same exception instance");
        }

        // Pattern exact, overlapping wildcard, invalid, and Unicode UTF-8 byte offsets.
        Pattern exact = Pattern.TryParsePattern("foo");
        Equal("foo", exact.Text, "Pattern exact text");
        Equal(-1, exact.StarIndex, "Pattern exact StarIndex");
        True(exact.IsValid(), "Pattern exact valid");
        True(exact.Matches("foo"), "Pattern exact matches");
        True(!exact.Matches("bar"), "Pattern exact mismatch");
        Equal("", exact.MatchedText("foo"), "Pattern exact MatchedText");
        Throws<InvalidOperationException>(() => exact.MatchedText("bar"), "Pattern exact MatchedText non-match");

        Pattern overlapping = Pattern.TryParsePattern("ab*ab");
        Equal(2, overlapping.StarIndex, "Pattern overlapping StarIndex");
        True(overlapping.IsValid(), "Pattern overlapping valid");
        True(!overlapping.Matches("ab"), "Pattern overlapping rejects short candidate");
        True(overlapping.Matches("abXab"), "Pattern overlapping matches X");
        Equal("X", overlapping.MatchedText("abXab"), "Pattern overlapping capture X");
        True(overlapping.Matches("abab"), "Pattern overlapping matches empty middle");
        Equal("", overlapping.MatchedText("abab"), "Pattern overlapping capture empty");
        True(overlapping.Matches("abXYZab"), "Pattern overlapping matches long middle");
        Equal("XYZ", overlapping.MatchedText("abXYZab"), "Pattern overlapping capture long");

        Pattern unicode = Pattern.TryParsePattern("\u524D*\u540E");
        Equal(3, unicode.StarIndex, "Pattern Unicode StarIndex is UTF-8 byte offset");
        True(unicode.IsValid(), "Pattern Unicode valid");
        True(unicode.Matches("\u524D\uD83D\uDE00\u540E"), "Pattern Unicode matches emoji");
        Equal("\uD83D\uDE00", unicode.MatchedText("\u524D\uD83D\uDE00\u540E"), "Pattern Unicode captures emoji");
        True(unicode.Matches("\u524D\u540E"), "Pattern Unicode matches empty middle");
        Equal("", unicode.MatchedText("\u524D\u540E"), "Pattern Unicode empty capture");
        Pattern accented = Pattern.TryParsePattern("\u00E9*");
        Equal(2, accented.StarIndex, "Pattern accented StarIndex");
        True(accented.Matches("\u00E9abc"), "Pattern accented matches");
        Equal("abc", accented.MatchedText("\u00E9abc"), "Pattern accented captures");

        Pattern starOnly = Pattern.TryParsePattern("*");
        Equal(0, starOnly.StarIndex, "Pattern star only index");
        True(starOnly.IsValid(), "Pattern star only valid");
        True(starOnly.Matches(""), "Pattern star only empty match");
        Equal("", starOnly.MatchedText(""), "Pattern star only empty capture");
        Equal("abc", starOnly.MatchedText("abc"), "Pattern star only full capture");

        Pattern invalid = Pattern.TryParsePattern("a*b*c");
        Equal(default(Pattern), invalid, "Pattern multiple stars equals zero pattern");
        Equal("", invalid.Text, "Pattern invalid Text is Go zero string");
        Equal(0, invalid.StarIndex, "Pattern invalid StarIndex zero");
        True(!invalid.IsValid(), "Pattern invalid IsValid false");
        Throws<ArgumentOutOfRangeException>(() => invalid.Matches("x"), "Pattern invalid Matches panics like Go slice");

        Pattern copied = unicode;
        copied.StarIndex = 1;
        True(unicode != copied, "Pattern value inequality");
        True(unicode == Pattern.TryParsePattern("\u524D*\u540E"), "Pattern value equality");
        True(Pattern.TryParsePattern("\u00E9*").Text.Length == 2, "Pattern keeps original text");

        // FindBestPatternMatch preserves the exact upstream condition and callback order.
        string[] bestPatterns = ["*", "a*", "ab*"];
        Equal("ab*", Pattern.FindBestPatternMatch(bestPatterns, Pattern.TryParsePattern, "abc"), "FindBestPatternMatch longest prefix");
        Equal("abc", Pattern.FindBestPatternMatch(new[] { "*", "abc" }, Pattern.TryParsePattern, "abc"), "FindBestPatternMatch later exact wins");
        Equal("*", Pattern.FindBestPatternMatch(new[] { "abc", "*" }, Pattern.TryParsePattern, "abc"), "FindBestPatternMatch later wildcard overrides earlier exact");
        Equal("", Pattern.FindBestPatternMatch(new[] { "x*", "y*" }, Pattern.TryParsePattern, "abc"), "FindBestPatternMatch no match returns string zero");
        Equal("", Pattern.FindBestPatternMatch<string>(null, Pattern.TryParsePattern, "abc"), "FindBestPatternMatch null slice returns zero");
        List<int> patternCalls = [];
        int bestValue = Pattern.FindBestPatternMatch(
            new[] { 10, 20 },
            value =>
            {
                patternCalls.Add(value);
                return Pattern.TryParsePattern("a*");
            },
            "abc");
        Equal(10, bestValue, "FindBestPatternMatch equal prefix keeps first");
        Equal("10,20", string.Join(',', patternCalls), "FindBestPatternMatch calls getPattern in order");

        // Unlimited and limited semaphores.
        UnlimitedSemaphore unlimitedSemaphore = new();
        Action unlimitedRelease1 = unlimitedSemaphore.Acquire();
        Action unlimitedRelease2 = unlimitedSemaphore.Acquire();
        True(ReferenceEquals(unlimitedRelease1, unlimitedRelease2), "UnlimitedSemaphore shared no-op release");
        unlimitedRelease1();
        unlimitedRelease2();
        using CancellationTokenSource canceledToken = new();
        canceledToken.Cancel();
        (Action Release, bool Acquired) unlimitedTry = unlimitedSemaphore.TryAcquire(canceledToken.Token);
        True(unlimitedTry.Acquired, "UnlimitedSemaphore TryAcquire ignores cancellation");
        unlimitedTry.Release();

        Throws<ArgumentOutOfRangeException>(() => new LimitedSemaphore(0), "LimitedSemaphore zero limit");
        Throws<ArgumentOutOfRangeException>(() => LimitedSemaphore.NewLimitedSemaphore(-1), "LimitedSemaphore negative limit");
        LimitedSemaphore limited = LimitedSemaphore.NewLimitedSemaphore(2);
        Action limitedRelease1 = limited.Acquire();
        Action limitedRelease2 = limited.Acquire();
        True(ReferenceEquals(limitedRelease1, limitedRelease2), "LimitedSemaphore shared release callback");
        using (CancellationTokenSource timeout = new(75))
        {
            (Action Release, bool Acquired) failed = limited.TryAcquire(timeout.Token);
            True(!failed.Acquired, "LimitedSemaphore TryAcquire cancellation");
            failed.Release();
        }
        using (CancellationTokenSource alreadyCanceled = new())
        {
            alreadyCanceled.Cancel();
            (Action Release, bool Acquired) failed = limited.TryAcquire(alreadyCanceled.Token);
            True(!failed.Acquired, "LimitedSemaphore TryAcquire already canceled");
            failed.Release();
        }
        limitedRelease1();
        limitedRelease2();
        (Action Release, bool Acquired) acquiredNow = limited.TryAcquire(CancellationToken.None);
        True(acquiredNow.Acquired, "LimitedSemaphore TryAcquire after release");
        acquiredNow.Release();

        LimitedSemaphore singleSlot = new(1);
        using ManualResetEventSlim firstAcquired = new(false);
        using ManualResetEventSlim releaseFirst = new(false);
        Task firstAcquireTask = Task.Run(() =>
        {
            Action release = singleSlot.Acquire();
            firstAcquired.Set();
            releaseFirst.Wait();
            release();
        });
        True(firstAcquired.Wait(2000), "LimitedSemaphore first acquire started");
        using ManualResetEventSlim secondStarted = new(false);
        int secondEntered = 0;
        Task secondAcquireTask = Task.Run(() =>
        {
            secondStarted.Set();
            Action release = singleSlot.Acquire();
            Interlocked.Exchange(ref secondEntered, 1);
            release();
        });
        True(secondStarted.Wait(2000), "LimitedSemaphore second acquire started");
        True(!secondAcquireTask.Wait(50), "LimitedSemaphore Acquire blocks while full");
        Equal(0, Volatile.Read(ref secondEntered), "LimitedSemaphore second not entered while full");
        releaseFirst.Set();
        True(Task.WaitAll(new[] { firstAcquireTask, secondAcquireTask }, 2000), "LimitedSemaphore tasks complete after release");
        Equal(1, Volatile.Read(ref secondEntered), "LimitedSemaphore second entered after release");

        // Single-threaded WorkGroup LIFO order, nested queue, inline thread, and done guard.
        Equal(1, WorkGroup.WorkGroupConcurrency(true), "WorkGroupConcurrency single-threaded");
        Equal(0, WorkGroup.WorkGroupConcurrency(false), "WorkGroupConcurrency parallel");
        int callerThread = Environment.CurrentManagedThreadId;
        WorkGroup single = WorkGroup.NewWorkGroup(1);
        List<string> singleOrder = [];
        List<int> singleThreads = [];
        single.Queue(() =>
        {
            singleThreads.Add(Environment.CurrentManagedThreadId);
            singleOrder.Add("first");
            single.Queue(() =>
            {
                singleThreads.Add(Environment.CurrentManagedThreadId);
                singleOrder.Add("nested");
            });
        });
        single.Queue(() =>
        {
            singleThreads.Add(Environment.CurrentManagedThreadId);
            singleOrder.Add("second");
        });
        single.RunAndWait();
        Equal("second,first,nested", string.Join(',', singleOrder), "Single-threaded LIFO order");
        for (int i = 0; i < singleThreads.Count; i++)
        {
            Equal(callerThread, singleThreads[i], "Single-threaded runs inline");
        }
        single.RunAndWait();
        Throws<InvalidOperationException>(() => single.Queue(() => { }), "Single-threaded Queue after RunAndWait");

        // Unlimited parallel group and negative concurrency validation.
        WorkGroup unlimited = WorkGroup.NewWorkGroup(0);
        int unlimitedCount = 0;
        for (int i = 0; i < 4; i++)
        {
            unlimited.Queue(() => Interlocked.Increment(ref unlimitedCount));
        }
        unlimited.RunAndWait();
        Equal(4, unlimitedCount, "Unlimited WorkGroup completes tasks");
        Throws<InvalidOperationException>(() => unlimited.Queue(() => { }), "Parallel Queue after RunAndWait");
        Throws<ArgumentOutOfRangeException>(() => WorkGroup.NewWorkGroup(-1), "WorkGroup negative concurrency");

        // Upstream concurrency-limit regression with nested Queue calls.
        const int limit = 3;
        const int depth = 2;
        const int children = 4;
        WorkGroup limitedGroup = WorkGroup.NewWorkGroup(limit);
        int running = 0;
        int maxRunning = 0;
        int completed = 0;
        using CountdownEvent allRootsRunning = new(limit);
        Action<int>? queue = null;
        queue = remaining =>
        {
            limitedGroup.Queue(() =>
            {
                int now = Interlocked.Increment(ref running);
                UpdateMax(ref maxRunning, now);
                if (remaining == depth)
                {
                    allRootsRunning.Signal();
                    if (!allRootsRunning.Wait(5000))
                    {
                        throw new TimeoutException("root workgroup barrier timed out");
                    }
                }
                if (remaining > 0)
                {
                    for (int i = 0; i < children; i++)
                    {
                        queue!(remaining - 1);
                    }
                }
                Thread.Yield();
                Interlocked.Decrement(ref running);
                Interlocked.Increment(ref completed);
            });
        };
        for (int i = 0; i < limit; i++)
        {
            queue(depth);
        }
        limitedGroup.RunAndWait();
        Equal(limit * (1 + children + children * children), completed, "WorkGroup concurrency completed count");
        Equal(limit, maxRunning, "WorkGroup concurrency limit reached");

        // WorkGroup waits for all functions and rethrows the stored exception instance.
        WorkGroup failingGroup = WorkGroup.NewWorkGroup(0);
        FormatException workGroupError = new("workgroup failure");
        int afterError = 0;
        failingGroup.Queue(() => throw workGroupError);
        failingGroup.Queue(() => Interlocked.Increment(ref afterError));
        ThrowsSame(() => failingGroup.RunAndWait(), workGroupError, "WorkGroup rethrows exception instance");
        Equal(1, afterError, "WorkGroup waits for all work before throwing");
        Throws<InvalidOperationException>(() => failingGroup.Queue(() => { }), "Failed WorkGroup done guard");

        // ThrottleGroup concurrency limiting, error propagation, and waiting for all tasks.
        const int throttleTaskCount = 8;
        LimitedSemaphore throttleSemaphore = LimitedSemaphore.NewLimitedSemaphore(2);
        ThrottleGroup throttle = ThrottleGroup.NewThrottleGroup(CancellationToken.None, throttleSemaphore);
        int throttleRunning = 0;
        int throttleMax = 0;
        int throttleCompleted = 0;
        int throttleStarted = 0;
        using CountdownEvent firstPair = new(2);
        for (int i = 0; i < throttleTaskCount; i++)
        {
            throttle.Go(() =>
            {
                int now = Interlocked.Increment(ref throttleRunning);
                UpdateMax(ref throttleMax, now);
                int position = Interlocked.Increment(ref throttleStarted);
                if (position <= 2)
                {
                    firstPair.Signal();
                }
                if (!firstPair.Wait(5000))
                {
                    return new TimeoutException("throttle barrier timed out");
                }
                Thread.Sleep(10);
                Interlocked.Decrement(ref throttleRunning);
                Interlocked.Increment(ref throttleCompleted);
                return null;
            });
        }
        Exception? throttleError = throttle.Wait();
        True(throttleError is null, "ThrottleGroup succeeds");
        Equal(throttleTaskCount, throttleCompleted, "ThrottleGroup completes all tasks");
        Equal(2, throttleMax, "ThrottleGroup respects concurrency limit");

        ThrottleGroup errorThrottle = ThrottleGroup.NewThrottleGroup(CancellationToken.None, new UnlimitedSemaphore());
        FormatException throttleFailure = new("throttle failure");
        using ManualResetEventSlim slowCompleted = new(false);
        errorThrottle.Go(() => throttleFailure);
        errorThrottle.Go(() =>
        {
            Thread.Sleep(80);
            slowCompleted.Set();
            return null;
        });
        Exception? returnedError = errorThrottle.Wait();
        True(ReferenceEquals(throttleFailure, returnedError), "ThrottleGroup returns first error instance");
        True(slowCompleted.IsSet, "ThrottleGroup Wait waits for all tasks");
        True(ReferenceEquals(returnedError, errorThrottle.Wait()), "ThrottleGroup Wait remains stable");

        ThrottleGroup thrownThrottle = ThrottleGroup.NewThrottleGroup(CancellationToken.None, new UnlimitedSemaphore());
        InvalidOperationException thrownThrottleError = new("thrown throttle error");
        thrownThrottle.Go(() => throw thrownThrottleError);
        True(ReferenceEquals(thrownThrottleError, thrownThrottle.Wait()), "ThrottleGroup captures thrown exception");

        Throws<ArgumentNullException>(
            () => ThrottleGroup.NewThrottleGroup(CancellationToken.None, null!),
            "ThrottleGroup null semaphore");

        return checks;
    }
}
