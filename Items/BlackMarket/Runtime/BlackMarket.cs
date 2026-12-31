using System;
using System.Collections.Generic;
using System.Linq;
using GameNet;
using GameNet.Persistence;
using GameNet.Security;
using UnityEngine;

/// <summary>
/// The Black Market, as in Albion Online: a chest or a mob that would give a sword asks whether a player has sold one. If so that one drops,
/// with its maker's name; if not the table's own sword does (or nothing, as the settings say), and the dealer pays more for swords.
/// <para>Optional: it does something only while the project has <see cref="BlackMarketSettings"/> that are on. It hooks into the drop tables at
/// one place (<see cref="ItemDropManager.Supplier"/>), keeps its book (<see cref="BlackMarketBook"/>) with the world
/// (<see cref="WorldStore"/>), and works where the game rules run: offline, on the host, on the server.</para>
/// <para>It is CLOSED when it could not keep what players sell (the world cannot be saved, its book cannot be read, crafting is locked for
/// players with accounts). Closed is as good as off: every table gives what stands in it. A crash may lose a piece, never double one.</para>
/// </summary>
public static class BlackMarket
{
    public const string Section = "blackMarket";
    private const string OldSection = "blackMarket.old";
    /// <summary>What was only asked for (not sold, not found) is written with the next thing that happens, or after so many seconds.</summary>
    private const double WriteAskedEvery = 60d;
    private const int MostNews = 40;
    /// <summary>On a server somebody who plays opens a chest, fells a mob or sees the dealer far more often than this (seconds): a longer silence was an empty server.</summary>
    private const double LongestSilence = 1800d;
    /// <summary>With saved characters every find is written to disk before it is handed out: so many at once, and so many a second, for all players together.</summary>
    private const double FindsAtOnce = 3d, FindsPerSecond = 2d;

    private static readonly LootSupplier supplier = new LootSupplier();
    private static readonly List<News> news = new List<News>();
    private static System.Random dice = new System.Random();
    private static BlackMarketBook book;
    private static string bookWorld, unreadable;
    private static int savedRevision;
    private static bool hooked, cannotWrite;
    private static double clock, markedAt, soughtAt;
    private static ValueMoveBudget finds;
    // (Tests: a book without a world behind it.)
    private static Func<bool> testDurable;
    private static Func<ItemSO, bool> testKeep;

    /// <summary>Something happened: a sale, a find, an unanswered wish (windows that show the market draw it again).</summary>
    public static event Action Changed;

    /// <summary>What happened lately, in words.</summary>
    public readonly struct News
    {
        public readonly double hours;
        public readonly string text;

        public News(double hours, string text)
        {
            this.hours = hours;
            this.text = text;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Forget();
        news.Clear();
        hooked = false;
        Changed = null;
        testDurable = null;
        testKeep = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Begin() => Apply();

    /// <summary>Turns itself on or off as the settings say now (at the start of the game, and when the switch is used while it runs).</summary>
    public static void Apply()
    {
        if (IsOn)
            ItemDropManager.Supplier = supplier;
        else if (ReferenceEquals(ItemDropManager.Supplier, supplier))
            ItemDropManager.Supplier = null;
        if (book != null && IsOn)
            book.Rules = BlackMarketSettings.Instance.Rules;
        soughtAt = double.MinValue;
        Raise();
    }

    /// <summary>Is it switched on in this project?</summary>
    public static bool IsOn => BlackMarketSettings.Instance != null && BlackMarketSettings.Instance.enabled;

    // ------------------------------------------------------------------ open and closed

    /// <summary>Why it is closed (empty while it is open). Asking opens it when it can be opened.</summary>
    public static string Closed
    {
        get
        {
            if (!IsOn)
                return "There is no Black Market in this game.";
            if (testDurable != null)
                return "";
            if (!NetAuthority.IsServer)
                return "Only the server knows.";
            if (PersistenceHooks.ServerManaged && !PersistenceHooks.AllowUnorderedFlows)
                return "Players with accounts cannot make anything here (Persistence Settings: Allow Unordered Flows is off).";
            if (!hooked)
            {
                hooked = true;
                WorldStore.Committing += Write;
                WorldStore.WorldChanged += Forget;
            }
            if (!WorldStore.IsOpen)
                return string.IsNullOrEmpty(WorldStore.Problem) ? "The world is not open." : WorldStore.Problem;
            if (book == null && unreadable == null)
                Read();
            if (unreadable != null)
                return unreadable;
            return cannotWrite ? "The market cannot be saved at the moment." : "";
        }
    }

    public static bool IsOpen => Closed.Length == 0;

    /// <summary>The book, up to date (null while the market is closed).</summary>
    public static BlackMarketBook Book
    {
        get
        {
            if (!IsOpen)
                return null;
            Advance();
            Seek();
            return book;
        }
    }

    /// <summary>The market's clock goes on by the time that was played. (A server runs on when everybody has left: that does not count.)</summary>
    private static void Advance()
    {
        double now = Time.timeAsDouble, played = now - clock;
        clock = now;
        if (!NetAuthority.HasLocalPlayer)
            played = CombatEntity.Players.Count > 0 ? Math.Min(played, LongestSilence) : 0d;
        book.Advance(played / 3600d);
    }

    private static void Read()
    {
        string json = WorldStore.Get(Section);
        BlackMarketSave save = null;
        bool newer = false;
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                save = JsonUtility.FromJson<BlackMarketSave>(json);
                newer = save != null && save.version > BlackMarketSave.CurrentVersion;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            if (save == null || newer)
            {
                unreadable = $"The saved market {(newer ? "is from a newer version of the game" : "cannot be read")}. Items ▸ Black Market... ▸ Start Over puts it aside.";
                Debug.LogWarning("[Black Market] " + unreadable + " Until then every drop table gives what stands in it.");
                return;
            }
        }
        Use(new BlackMarketBook(BlackMarketSettings.Instance.Rules, save), WorldStore.WorldId);
        savedRevision = string.IsNullOrEmpty(json) ? 0 : book.Revision;
        int asked = book.Lines.Count(l => book.Wanted(l.kind, l.grade) > 0);
        Tell($"Open. {book.Stock.Count} piece{(book.Stock.Count == 1 ? "" : "s")} waiting from earlier{(asked > 0 ? $", {asked} kind{(asked == 1 ? "" : "s")} of things wanted" : "")}.");
    }

    private static void Use(BlackMarketBook b, string world)
    {
        book = b;
        bookWorld = world;
        clock = Time.timeAsDouble;
        markedAt = clock;
        soughtAt = double.MinValue;
    }

    /// <summary>Another world, or the game begins: what was read is forgotten (it was written before the world closed).</summary>
    private static void Forget()
    {
        book = null;
        bookWorld = unreadable = null;
        savedRevision = 0;
        cannotWrite = false;
        finds = null;
    }

    /// <summary>
    /// Puts the book into the world that is being written. It never throws: then nobody's world could be saved. But the market closes until it works
    /// again, for what is not written must not be handed out.
    /// </summary>
    private static void Write()
    {
        if (book == null)
            return;
        try
        {
            // (The hours of play since the last sale or find: when the world closes they are written too.)
            Advance();
            if (book.Revision == savedRevision && !WorldStore.Closing)
                return;
            WorldStore.Put(Section, JsonUtility.ToJson(book.Save));
            savedRevision = book.Revision;
            cannotWrite = false;
        }
        catch (Exception e)
        {
            if (!cannotWrite)
                Debug.LogException(e);
            cannotWrite = true;
        }
    }

    /// <summary>
    /// May a find be written to disk now? It stops the game for some milliseconds, so there is a limit for a player and one for the whole server:
    /// when a raid fells a room in one blow, who comes too late finds the table's own, and the pieces wait.
    /// </summary>
    private static bool MayWrite(CombatEntity player) =>
        ValueMoves.DurableWriteBudget(player.gameObject) == null && (finds ??= new ValueMoveBudget(MonotonicClock.NowMs, FindsAtOnce, FindsPerSecond)).TryStart(0);

    /// <summary>Is the book as it is now on disk when this returns?</summary>
    private static bool WriteNow() => testDurable != null ? testDurable() : WorldStore.CommitNow() && savedRevision == book.Revision;

    /// <summary>Is there something to forget: an open market, or a saved one that cannot be read?</summary>
    public static bool CanStartOver => IsOn && (IsOpen || unreadable != null);

    /// <summary>Forgets everything: what waits, what is wanted, the purse. A saved market that could not be read is put aside, not thrown away.</summary>
    public static void StartOver()
    {
        if (!CanStartOver)
            return;
        if (testDurable == null)
        {
            string json = WorldStore.Get(Section);
            if (unreadable != null && !string.IsNullOrEmpty(json))
                WorldStore.Put(OldSection, json);
            unreadable = null;
            Use(new BlackMarketBook(BlackMarketSettings.Instance.Rules), WorldStore.WorldId);
            savedRevision = 0;
            WorldStore.MarkDirty();
        }
        else
            Use(new BlackMarketBook(BlackMarketSettings.Instance.Rules), bookWorld);
        Tell("Everything was forgotten: a new market.");
        Raise();
    }

    /// <summary>Tests: a market with this book and no world behind it. <paramref name="durable"/>: could it be written; <paramref name="keep"/>: is a sold piece's item kept.</summary>
    internal static void UseForTests(BlackMarketBook b, Func<bool> durable = null, Func<ItemSO, bool> keep = null, int seed = 1)
    {
        Forget();
        news.Clear();
        testDurable = b != null ? durable ?? (() => true) : null;
        testKeep = keep;
        dice = new System.Random(seed);
        if (b != null)
            Use(b, "test");
        Apply();
    }

    // ------------------------------------------------------------------ what loot can ask for

    /// <summary>Finds out which kinds of things in which price classes the drop tables can ask for.</summary>
    private static void Seek()
    {
        // (Tables are changed in the editor while the game runs: they are looked through again now and then.)
        double now = Time.timeAsDouble;
        if (now - soughtAt < 20d)
            return;
        soughtAt = now;
        BlackMarketSettings s = BlackMarketSettings.Instance;
        var can = new HashSet<(string kind, int grade)>();
        var onTop = GearGroups.None;
        // (Many tables share the same few inside them: an item that is judged is not judged again.)
        HashSet<ItemSO> items = new HashSet<ItemSO>(), judged = new HashSet<ItemSO>();
        foreach (ItemDropTable t in ItemDropManager.Instance.AllTables())
        {
            if (!MayAsk(t))
                continue;
            items.Clear();
            t.CollectItems(items);
            foreach (ItemSO i in items)
            {
                if (judged.Contains(i))
                    continue;
                bool wanted = Asks(i, out string kind, out double worth, out _) && CanBeMade(kind, worth);
                if (wanted && MakersOf(t, i) == LootMakers.ServerMade)
                    continue;   // (another table may let a player's piece take its place)
                judged.Add(i);
                if (wanted)
                    can.Add((kind, BlackMarketRules.GradeOf(worth)));
            }
            onTop |= OnTop(t);
        }
        foreach (string kind in BlackMarketGoods.Kinds)
            if ((BlackMarketGoods.GroupOf(kind) & onTop & s.buys) != 0)
                foreach (CraftDesign d in BlackMarketGoods.DesignsOf(kind))
                    can.Add((kind, BlackMarketRules.GradeOf(d.price)));
        book.Seek(can.Select(l => new KeyValuePair<string, int>(l.kind, l.grade)));
    }

    /// <summary>
    /// Can a find come out of a table? Not when it is only there for sources that do not ask (the urns' table while Urns And Barrels are off):
    /// what is sold for those would lie in the store for ever. A table that is no default one may hang on any chest or mob.
    /// </summary>
    public static bool MayAsk(ItemDropTable t)
    {
        ItemDropManager m = ItemDropManager.Instance;
        var by = BlackMarketSources.None;
        if (t == m.chestTable) by |= BlackMarketSources.Chests;
        if (t == m.breakableTable) by |= BlackMarketSources.Breakables;
        if (t == m.TableForMob(false, false)) by |= BlackMarketSources.Mobs;
        if (t == m.TableForMob(true, false)) by |= BlackMarketSources.Elites;
        if (t == m.TableForMob(false, true)) by |= BlackMarketSources.Bosses;
        BlackMarketSources asks = BlackMarketSettings.Instance != null ? BlackMarketSettings.Instance.askedBy : BlackMarketSources.None;
        return by == BlackMarketSources.None ? asks != BlackMarketSources.None : (by & asks) != 0;
    }

    /// <summary>What a table - or one that is rolled inside it - gives on top (see <see cref="ItemDropTable.playersChance"/>).</summary>
    internal static GearGroups OnTop(ItemDropTable t, int depth = 0)
    {
        if (t == null || depth > 8)
            return GearGroups.None;
        GearGroups gear = t.playersChance > 0f ? t.playersGear : GearGroups.None;
        foreach (ItemDropGroup g in t.groups)
            if (g != null)
                gear |= OnTop(g.table, depth + 1);
        return gear;
    }

    /// <summary>Who makes an item a table gives: the table's own word, else the settings'.</summary>
    public static LootMakers MakersOf(ItemDropTable table, ItemSO item)
    {
        BlackMarketSettings s = BlackMarketSettings.Instance;
        LootMakers m = table != null ? table.MakersOf(item) : LootMakers.AsInTheSettings;
        if (m == LootMakers.AsInTheSettings && s != null)
            m = s.loot;
        return m == LootMakers.AsInTheSettings ? LootMakers.PlayersFirst : m;
    }

    /// <summary>
    /// Is a rolled item one that asks for a player's piece? Then for what: that piece takes its place - or comes with it (<paramref name="onTop"/>)
    /// where the item has a power of its own but players make the like: rings, amulets, trinkets.
    /// </summary>
    public static bool Asks(ItemSO item, out string kind, out double worth, out bool onTop)
    {
        kind = null;
        worth = 0d;
        onTop = false;
        BlackMarketSettings s = BlackMarketSettings.Instance;
        if (s == null || item == null || !item.CanBeSold || s.IsServerMade(item) || ItemDropManager.Instance.IsBlocked(item) || !BlackMarketGoods.Rolled(item, out kind, out worth, out _))
            return false;
        GearGroups group = BlackMarketGoods.GroupOf(kind);
        onTop = BlackMarketGoods.IsSpecial(item);
        return (group & s.buys) != 0 && (!onTop || group == GearGroups.Jewellery);
    }

    /// <summary>Could a player make something that costs as much as the class such a thing falls into?</summary>
    private static bool CanBeMade(string kind, double worth) => BlackMarketGoods.CanBeMade(kind, BlackMarketRules.From(BlackMarketRules.GradeOf(worth)));

    /// <summary>What kind of source something is: a chest, a mob...</summary>
    private static BlackMarketSources SourceOf(GameObject source, out string name)
    {
        name = "A chest";
        CombatEntity mob = source != null ? CombatEntity.Resolve(source) : null;
        if (mob != null)
        {
            if (mob.Kind == CombatEntity.EntityKind.Player)
                return BlackMarketSources.None;
            ItemDropOnDeath.Describe(mob, out _, out bool elite, out bool boss);
            name = boss ? "A boss" : elite ? "An elite" : "A mob";
            return boss ? BlackMarketSources.Bosses : elite ? BlackMarketSources.Elites : BlackMarketSources.Mobs;
        }
        if (source == null || source.GetComponent<ProceduralDungeon.DungeonBreakable>() == null)
            return BlackMarketSources.Chests;
        name = "Something that broke";
        return BlackMarketSources.Breakables;
    }

    // ------------------------------------------------------------------ loot

    /// <summary>One piece on its way from the store into the world.</summary>
    private sealed class Pick
    {
        public BlackMarketUnit unit;
        public ItemSO item;
        /// <summary>What the table gave in its place (nothing for a piece that came on top).</summary>
        public ItemStack instead;
    }

    private sealed class LootSupplier : ILootSupplier
    {
        public void Supply(in LootDrop drop, List<ItemStack> items) => BlackMarket.Supply(drop, items);

        public ItemStack Returned(in ItemStack stack)
        {
            if (!(stack.from is Pick p))
                return default;
            if (book != null)
            {
                book.PutBack(p.unit);
                MarkDirty();
            }
            return p.instead;
        }
    }

    private static void Supply(in LootDrop drop, List<ItemStack> items)
    {
        BlackMarketSettings s = BlackMarketSettings.Instance;
        CombatEntity player = AbilityAbsorption.PlayerSide(drop.looter);
        if (s == null || player == null || (SourceOf(drop.source, out string source) & s.askedBy) == 0)
            return;
        BlackMarketBook b = Book;
        if (b == null)
            return;

        // 1. What is there for whom. Nothing is taken yet.
        var picks = new List<Pick>();
        var result = new List<ItemStack>(items.Count + 1);
        var asked = new List<(string kind, int grade, double missed)>();
        var words = new List<string>();
        foreach (ItemStack rolled in items)
        {
            LootMakers makers = rolled.item != null && rolled.from == null ? MakersOf(drop.table, rolled.item) : LootMakers.ServerMade;
            if (makers == LootMakers.ServerMade || !Asks(rolled.item, out string kind, out double worth, out bool onTop))
            {
                result.Add(rolled);
                continue;
            }
            int grade = BlackMarketRules.GradeOf(worth);
            bool canBeMade = CanBeMade(kind, worth);
            // (The table's own stays when it is something players cannot make, and until they have taken it over.)
            bool ownStays = onTop || makers != LootMakers.OnlyPlayers || !canBeMade || !(b.Line(kind, grade) is BlackMarketLine l) || l.allSold < BlackMarketRules.HandedOver;
            // (Each pickup asks once, for one piece: of ten throwing knives in a pile one can be a player's.)
            int stack = Mathf.Max(1, rolled.item.StackMax), kept = 0;
            for (int left = rolled.quantity; left > 0; left -= stack)
            {
                int n = Mathf.Min(left, stack);
                if (makers == LootMakers.HalfAndHalf && dice.NextDouble() < 0.5)
                {
                    kept += n;
                    continue;
                }
                Pick p = Choose(b, kind, grade, picks);
                if (canBeMade)
                    asked.Add((kind, grade, p == null ? worth : 0d));
                if (p != null)
                {
                    // (Hers takes the place of one. The rest of a pile stays where the table's own would.)
                    int gone = onTop ? 0 : ownStays ? 1 : n;
                    kept += n - gone;
                    if (gone > 0)
                        p.instead = new ItemStack(rolled.item, gone);
                    picks.Add(p);
                    words.Add($"{source} gave {Words(p.unit)}, {(onTop ? "with" : "instead of")} {rolled.item.Name}.");
                    continue;
                }
                if (ownStays)
                    kept += n;
                if (canBeMade)
                    words.Add($"{source} asked for {Words(kind, grade)}: there is none, so {(ownStays ? "the table's own " + rolled.item.Name : "nothing")} came out.");
            }
            if (kept > 0)
                result.Add(new ItemStack(rolled.item, kept) { values = rolled.values });
        }
        foreach (ItemDropTable t in drop.rolled)
            if (t.playersChance > 0f && dice.NextDouble() < Mathf.Clamp01(t.playersChance * drop.chance))
                OneMore(b, t.playersGear & s.buys, source, picks, asked, words);
        if (asked.Count == 0 && picks.Count == 0)
            return;

        // 2. It leaves the store, in one step. From here on whatever goes wrong puts it back.
        try
        {
            foreach ((string kind, int grade, double missed) in asked)
                b.Ask(kind, grade, missed);
            foreach (Pick p in picks)
                b.TakeOut(p.unit);
            // With saved characters the store is on disk without it before anybody can hold it: a crash loses a piece, never doubles one.
            if (picks.Count > 0 && PersistenceHooks.ServerManaged && (!MayWrite(player) || !WriteNow()))
            {
                foreach (Pick p in picks)
                {
                    b.PutBack(p.unit);
                    if (p.instead.item != null)
                        result.Add(p.instead);
                }
                picks.Clear();
                words.Clear();
            }
        }
        catch
        {
            foreach (Pick p in picks)
                b.PutBack(p.unit);
            throw;
        }
        items.Clear();
        // (The players' pieces first: should one of the table's own fail to appear in the world, they lie there already.)
        foreach (Pick p in picks)
            items.Add(new ItemStack(p.item, 1) { values = p.unit.uses >= 0 ? new List<int> { p.unit.uses } : null, from = p });
        items.AddRange(result);
        if (picks.Count > 0 || Time.timeAsDouble - markedAt > WriteAskedEvery)
            MarkDirty();

        // 3. Words.
        foreach (string w in words)
            Tell(w);
        if (s.tellWho && picks.Count > 0)
            Announce(player, picks);
        Raise();
    }

    /// <summary>The piece that answers a rolled item (null = nobody has sold one).</summary>
    private static Pick Choose(BlackMarketBook b, string kind, int grade, List<Pick> taken)
    {
        ItemSO item = null;
        BlackMarketUnit u = b.Find(kind, grade, x => Fits(b, x, taken, out item));
        return u != null ? new Pick { unit = u, item = item } : null;
    }

    private static bool Fits(BlackMarketBook b, BlackMarketUnit u, List<Pick> taken, out ItemSO item)
    {
        item = null;
        if (taken.Exists(p => p.unit == u))
            return false;
        item = ItemDatabase.Item(u.item);
        if (item != null && item.Prefab != null)
            return true;
        b.SetAside(u);
        Debug.LogWarning($"[Black Market] '{u.name}' ({u.item}) is unknown on this machine (its crafting design or its file is gone). It is kept aside and tried again when the world is opened the next time.");
        return false;
    }

    /// <summary>One thing more: any piece a player made, of the kinds the table wants.</summary>
    private static void OneMore(BlackMarketBook b, GearGroups gear, string source, List<Pick> picks, List<(string kind, int grade, double missed)> asked, List<string> words)
    {
        ItemSO item = null;
        BlackMarketUnit u = b.FindAny(x => (BlackMarketGoods.GroupOf(x.kind) & gear) != 0, x => Fits(b, x, picks, out item), dice.NextDouble);
        if (u != null)
        {
            asked.Add((u.kind, u.grade, 0d));
            picks.Add(new Pick { unit = u, item = item });
            words.Add($"{source} gave {Words(u)}, on top.");
            return;
        }
        List<CraftDesign> designs = BlackMarketGoods.Kinds.Where(k => (BlackMarketGoods.GroupOf(k) & gear) != 0).SelectMany(BlackMarketGoods.DesignsOf).ToList();
        if (designs.Count == 0)
            return;
        CraftDesign d = designs[dice.Next(designs.Count)];
        string kind = BlackMarketGoods.KindOf(d);
        int grade = BlackMarketRules.GradeOf(d.price);
        asked.Add((kind, grade, d.price));
        words.Add($"{source} asked for {Words(kind, grade)}: there is none.");
    }

    // ------------------------------------------------------------------ selling (see BlackMarketService)

    /// <summary>Is the item of a piece still known here after a restart?</summary>
    internal static bool Keep(ItemSO item) => testKeep != null ? testKeep(item) : CraftItems.Keep(item);

    /// <summary>The world whose market is open (a sale that is confirmed late must not reach another one).</summary>
    internal static string World => bookWorld;

    /// <summary>A sale is through: the piece is the market's.</summary>
    internal static void Bought(in BlackMarketOffer offer, BlackMarketUnit u, ItemSO item, string world)
    {
        if (!IsOpen || bookWorld != world || book.Holds(u.mark))
        {
            Debug.LogWarning($"[Black Market] '{u.name}' ({u.item}) was sold, but the market it was sold to is no longer open: the piece is lost.");
            return;
        }
        BlackMarketBook b = Book;
        b.Buy(offer, u);
        CraftItems.MarkSold(item);
        MarkDirty();
        Tell($"{Words(u)}, was sold for {offer.price}.");
        Raise();
    }

    /// <summary>Everything the dealer bought can be found at once (a button in the editor).</summary>
    public static void DeliverNow()
    {
        Book?.DeliverNow();
        Raise();
    }

    /// <summary>Tells who listens. Whoever fails at it must not undo a sale or a find: the pieces are out of one hand and not yet in the other.</summary>
    private static void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    private static void MarkDirty()
    {
        markedAt = Time.timeAsDouble;
        if (testDurable == null)
            WorldStore.MarkDirty();
    }

    // ------------------------------------------------------------------ words

    /// <summary>"a sword worth 30 to 90": what loot asked for.</summary>
    public static string Words(string kind, int grade) => $"{BlackMarketGoods.NameOf(kind)} worth {Range(grade)}";

    /// <summary>"30 to 90", "less than 10".</summary>
    public static string Range(int grade) => grade <= 0 ? $"less than {BlackMarketRules.To(0):0}" : $"{BlackMarketRules.From(grade):0} to {BlackMarketRules.To(grade):0}";

    private static string Words(BlackMarketUnit u) => string.IsNullOrEmpty(u.maker) ? u.name : $"{u.name}, made by {u.maker}";

    /// <summary>What happened lately, the newest last (only in memory).</summary>
    public static IReadOnlyList<News> Lately => news;

    private static void Tell(string text)
    {
        news.Add(new News(book != null ? book.Now : 0d, text));
        if (news.Count > MostNews)
            news.RemoveAt(0);
        if (ItemDropManager.Instance.logDrops)
            Debug.Log("[Black Market] " + text);
    }

    private static void Announce(CombatEntity player, List<Pick> picks)
    {
        string key = PlayerKeys.Of(player);
        try
        {
            Pick first = picks[0];
            string text = picks.Count == 1 && !string.IsNullOrEmpty(key) && first.unit.seller == key
                ? $"Your own {first.unit.name}: you sold it to the Black Market."
                : "Made by players: " + string.Join(", ", picks.Select(p => string.IsNullOrEmpty(p.unit.maker) ? p.unit.name : $"{p.unit.name} ({p.unit.maker})"));
            HubWorld.HubWorldMessages.Send(player, text);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }
}
