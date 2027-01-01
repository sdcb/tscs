using System.Globalization;
using System.Runtime.CompilerServices;
using TypeScriptCS.Core;

namespace TypeScriptCS.Verify.Core;

internal static class ArenaLinkStoreChecks
{
    private struct Counter
    {
        internal int Value;
        internal string? Label;
    }

    private struct LinkCounter
    {
        internal int Value;
        internal string? Name;
    }

    private struct EmptyValue
    {
    }

    [InlineArray(65528)]
    private struct LargePadding
    {
        private byte _element0;
    }

    private struct LargeValue
    {
        internal object? Reference;
        internal LargePadding Padding;
    }

    private static ref LargeValue AllocateFirstLarge(ref Arena<LargeValue> arena, out WeakReference weak)
    {
        ref LargeValue retained = ref arena.New();
        object marker = new();
        retained.Reference = marker;
        weak = new WeakReference(marker);
        marker = null!;
        return ref retained;
    }

    private static void FullCollect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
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

        // Arena mixed single values, exact-length slices, clone, and post-reset lifetime.
        Arena<Counter> arena = default;
        True(arena.NewSlice(0) is null, "Arena NewSlice(0) nil");
        Throws<ArgumentOutOfRangeException>(() => arena.NewSlice(-1), "Arena negative slice size");
        ref Counter first = ref arena.New();
        first.Value = 1;
        first.Label = "first";

        Counter[] small = arena.NewSlice1(new Counter { Value = 3, Label = "small" });
        Counter[] copyOfSmall = arena.Clone(small)!;
        True(!ReferenceEquals(small, copyOfSmall), "Arena Clone allocates new array");
        small[0].Value = 4;

        List<Counter[]> slices = [];
        foreach (int size in new[] { 1, 2, 31, 32, 33, 64, 100 })
        {
            Counter[] slice = arena.NewSlice(size)!;
            Equal(size, slice.Length, $"Arena NewSlice({size}) length");
            for (int i = 0; i < slice.Length; i++)
            {
                Equal(0, slice[i].Value, $"Arena slice({size}) zero value");
                Equal(null, slice[i].Label, $"Arena slice({size}) zero label");
                slice[i] = new Counter
                {
                    Value = i + size,
                    Label = size.ToString(CultureInfo.InvariantCulture),
                };
            }
            slices.Add(slice);

            ref Counter newValue = ref arena.New();
            Equal(0, newValue.Value, "Arena interleaved New zero value");
            Equal(null, newValue.Label, "Arena interleaved New zero label");
        }

        Counter[] values = arena.NewSlice(100)!;
        Equal(100, values.Length, "Arena 100-element slice length");
        for (int i = 0; i < values.Length; i++)
        {
            values[i].Value = i;
        }

        ref Counter last = ref arena.New();
        last.Value = 2;
        last.Label = "last";
        for (int i = 0; i < 1024; i++)
        {
            ref Counter discarded = ref arena.New();
            discarded.Value = -1;
        }

        True(!Unsafe.AreSame(ref first, ref last), "Arena New slots have distinct identities");
        arena = default;
        FullCollect();

        Equal(1, first.Value, "Arena first survives reset");
        Equal("first", first.Label, "Arena first label survives reset");
        Equal(2, last.Value, "Arena last survives reset");
        Equal("last", last.Label, "Arena last label survives reset");
        Equal(4, small[0].Value, "Arena single slice mutation survives");
        Equal("small", small[0].Label, "Arena single slice label survives");
        Equal(3, copyOfSmall[0].Value, "Arena clone independent value");
        Equal("small", copyOfSmall[0].Label, "Arena clone label");
        foreach (Counter[] slice in slices)
        {
            for (int i = 0; i < slice.Length; i++)
            {
                Equal(i + slice.Length, slice[i].Value, "Arena mixed slice value");
                Equal(slice.Length.ToString(CultureInfo.InvariantCulture), slice[i].Label, "Arena mixed slice label");
            }
        }
        for (int i = 0; i < values.Length; i++)
        {
            Equal(i, values[i].Value, "Arena values survives reset");
        }

        // Zero-sized values and Go string zero initialization.
        Arena<EmptyValue> zeroArena = default;
        for (int i = 0; i < 1024; i++)
        {
            ref EmptyValue empty = ref zeroArena.New();
            True(!Unsafe.IsNullRef(ref empty), "Arena zero-sized New is non-null ref");
        }
        EmptyValue[] manyEmpty = zeroArena.NewSlice(300)!;
        Equal(300, manyEmpty.Length, "Arena zero-sized NewSlice length");

        Arena<string> stringArena = default;
        string[] emptyStrings = stringArena.NewSlice(3)!;
        Equal(3, emptyStrings.Length, "Arena string slice length");
        for (int i = 0; i < emptyStrings.Length; i++)
        {
            Equal("", emptyStrings[i], "Arena string slice Go zero value");
        }
        ref string emptyString = ref stringArena.New();
        Equal("", emptyString, "Arena single string Go zero value");
        Equal("b", stringArena.Clone(["a", "b"])![1], "Arena clone string value");

        // Clone null/empty and reference preservation.
        Arena<Counter> cloneArena = default;
        True(cloneArena.Clone(null) is null, "Arena Clone null returns null");
        True(cloneArena.Clone(Array.Empty<Counter>()) is null, "Arena Clone empty returns nil");
        Counter sourceCounter = new() { Value = 7, Label = "source" };
        Counter[] cloned = cloneArena.Clone([sourceCounter])!;
        Equal(sourceCounter.Value, cloned[0].Value, "Arena Clone copies struct value");
        Equal(sourceCounter.Label, cloned[0].Label, "Arena Clone keeps string reference");
        cloned[0].Value = 8;
        Equal(7, sourceCounter.Value, "Arena Clone independent of source");

        // Arena copy shares the current backing chunk and snapshots length.
        Arena<int> originalArena = default;
        ref int firstInt = ref originalArena.New();
        firstInt = 1;
        ref int secondInt = ref originalArena.New();
        secondInt = 2;
        ref int thirdInt = ref originalArena.New();
        thirdInt = 3;
        Arena<int> copiedArena = originalArena;
        ref int copyFourth = ref copiedArena.New();
        copyFourth = 22;
        ref int originalFourth = ref originalArena.New();
        True(Unsafe.AreSame(ref copyFourth, ref originalFourth), "Arena copy shares backing slot");
        Equal(22, originalFourth, "Arena copy observes prior written slot");
        originalFourth = 33;
        Equal(33, copyFourth, "Arena copy slot mutation shared");

        // Large single-value chunks do not retain discarded chunks after arena reset.
        True(Unsafe.SizeOf<LargeValue>() > 65528, "LargeValue triggers one-element arena chunks");
        Arena<LargeValue> largeArena = default;
        ref LargeValue retainedLarge = ref AllocateFirstLarge(ref largeArena, out WeakReference firstMarker);
        for (int i = 1; i < 300; i++)
        {
            retainedLarge = ref largeArena.New();
            object marker = new();
            retainedLarge.Reference = marker;
            if (i == 299)
            {
                retainedLarge.Reference = marker;
            }
        }
        largeArena = default;
        FullCollect();
        True(!firstMarker.IsAlive, "Arena resets release discarded large chunks");
        True(retainedLarge.Reference is not null, "Arena retained large ref remains alive");

        // LinkStore stable refs, lookup behavior, copy sharing, and ref lifetime.
        LinkStore<int, LinkCounter> links = default;
        True(!links.Has(1), "LinkStore absent Has");
        True(links.TryGet(1) is null, "LinkStore absent TryGet");
        ref LinkCounter one = ref links.Get(1);
        Equal(0, one.Value, "LinkStore Get zero-initializes");
        ref LinkCounter oneAgain = ref links.Get(1);
        True(Unsafe.AreSame(ref one, ref oneAgain), "LinkStore Get returns same slot ref");
        one.Value = 42;
        one.Name = "one";
        Equal(42, oneAgain.Value, "LinkStore mutation visible through prior ref");
        True(links.Has(1), "LinkStore Has allocated key");
        LinkRef<LinkCounter>? maybeOne = links.TryGet(1);
        True(maybeOne is not null, "LinkStore TryGet allocated");
        LinkRef<LinkCounter> oneLink = maybeOne!.Value;
        True(Unsafe.AreSame(ref one, ref oneLink.Value), "LinkStore TryGet ref identity");
        Equal("one", oneLink.Value.Name, "LinkStore TryGet value");

        ref LinkCounter two = ref links.Get(2);
        two.Value = 2;
        True(!Unsafe.AreSame(ref one, ref two), "LinkStore different keys distinct slots");

        for (int i = 100; i < 1100; i++)
        {
            ref LinkCounter many = ref links.Get(i);
            many.Value = i;
        }
        Equal(42, one.Value, "LinkStore first value survives growth");
        LinkRef<LinkCounter>? foundTwo = links.TryGet(2);
        LinkRef<LinkCounter> twoLink = foundTwo!.Value;
        True(Unsafe.AreSame(ref twoLink.Value, ref two), "LinkStore LinkRef equality");

        LinkStore<int, LinkCounter> copiedLinks = links;
        ref LinkCounter sharedOne = ref copiedLinks.Get(1);
        True(Unsafe.AreSame(ref one, ref sharedOne), "LinkStore copy shares entries");
        Equal(42, sharedOne.Value, "LinkStore copy value");

        ref LinkCounter retainedLink = ref links.Get(77);
        retainedLink.Value = 99;
        links = default;
        copiedLinks = default;
        FullCollect();
        Equal(99, retainedLink.Value, "LinkStore retained ref survives reset");
        Equal(42, one.Value, "LinkStore earlier ref survives reset");

        // PagedLinkStore page geometry, sparse allocation, identity, and lifetime.
        Equal(8, LinkStore.LinkPageShift, "LinkPageShift");
        Equal(256, LinkStore.LinkPageSize, "LinkPageSize");
        Equal(255, LinkStore.LinkPageMask, "LinkPageMask");

        PagedLinkStore<LinkCounter> paged = default;
        True(!paged.Has(0), "PagedLinkStore absent Has");
        True(paged.TryGet(0) is null, "PagedLinkStore absent TryGet");
        ref LinkCounter p0 = ref paged.Get(0);
        p0.Value = 100;
        ref LinkCounter p0Again = ref paged.Get(0);
        True(Unsafe.AreSame(ref p0, ref p0Again), "PagedLinkStore Get same ref");
        ref LinkCounter p1 = ref paged.Get(1);
        p1.Value = 1;
        ref LinkCounter p255 = ref paged.Get(255);
        p255.Value = 255;
        ref LinkCounter p256 = ref paged.Get(256);
        p256.Value = 256;
        ref LinkCounter p512 = ref paged.Get(512);
        p512.Value = 512;
        True(!Unsafe.AreSame(ref p0, ref p1), "PagedLinkStore adjacent slots distinct");
        True(!Unsafe.AreSame(ref p255, ref p256), "PagedLinkStore page boundary distinct");
        True(!paged.Has(2), "PagedLinkStore hole remains absent");
        True(paged.TryGet(2) is null, "PagedLinkStore hole TryGet null");
        Equal(100, p0Again.Value, "PagedLinkStore original value preserved");
        LinkRef<LinkCounter>? paged256 = paged.TryGet(256);
        LinkRef<LinkCounter> paged256Link = paged256!.Value;
        True(Unsafe.AreSame(ref paged256Link.Value, ref p256), "PagedLinkStore TryGet same link");
        paged256Link.Value.Value = 257;
        Equal(257, p256.Value, "PagedLinkStore LinkRef writes through");
        True(!paged.Has(ulong.MaxValue), "PagedLinkStore huge key Has false");
        True(paged.TryGet(ulong.MaxValue) is null, "PagedLinkStore huge key TryGet null");
        Throws<ArgumentOutOfRangeException>(() => paged.Get(ulong.MaxValue), "PagedLinkStore huge key Get throws");

        paged = default;
        FullCollect();
        Equal(100, p0.Value, "PagedLinkStore ref survives reset");
        Equal(257, p256.Value, "PagedLinkStore page-two ref survives reset");

        // PagedLinkStore with reference values keeps the same object.
        PagedLinkStore<object> objectLinks = default;
        ref object objectSlot = ref objectLinks.Get(260);
        True(objectSlot is null, "PagedLinkStore reference value zero");
        object markerObject = new();
        objectSlot = markerObject;
        ref object objectAgain = ref objectLinks.Get(260);
        True(ReferenceEquals(markerObject, objectAgain), "PagedLinkStore reference identity");

        PagedLinkStore<LargeValue> largeLinks = default;
        ref LargeValue largeSlot = ref largeLinks.Get(300);
        object largeMarker = new();
        largeSlot.Reference = largeMarker;
        ref LargeValue largeSlotAgain = ref largeLinks.Get(300);
        True(Unsafe.AreSame(ref largeSlot, ref largeSlotAgain), "PagedLinkStore large value stable ref");
        True(ReferenceEquals(largeMarker, largeSlotAgain.Reference), "PagedLinkStore large value reference");

        return checks;
    }
}
