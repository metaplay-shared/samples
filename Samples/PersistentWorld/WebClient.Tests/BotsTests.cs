using Game.Logic;
using Metaplay.Core.Math;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of the bot client (<c>Backend/BotClient</c>).
/// The tests start bots as a process against the running stack, and check that:
/// <list type="bullet">
/// <item>the bots join the world they are aimed at, and walk around in it;</item>
/// <item>they drop items and pick up what other bots dropped, or stand and drop and pick up a stack of their own over and over;</item>
/// <item>they run their "errands": farming, visiting the merchant, trading, chatting and digging for treasure, or only the ones they
/// are given;</item>
/// <item>they take up a change to their options file while they run.</item>
/// </list>
/// The tests watch the bots through the admin API's map of the world, and through the bot client's own log and its reports of the
/// bots' item traffic and errands.
/// No browser is involved.
/// Requires a running game server and a built bot client: the harness builds and starts both (<c>run_e2e.py</c>), and by hand,
/// run a <c>metaplay dev server</c> and build the bot client with <c>dotnet build Backend/BotClient/BotClient.csproj</c>.
/// <para>
/// The bots are aimed at a world of the test's own (<c>BotBehaviour:TargetWorldId</c>) rather than left to choose one, so that they
/// don't walk into another test's world while the suite runs in parallel.
/// The bots' choices are unit-tested instead: which world a bot chooses from a list, what it drops, and which stack it picks up or
/// walks to (<c>BotChoicesTests</c>), and its errands' choices and its steps in a trade (<c>BotErrandsTests</c>).
/// </para>
/// </summary>
[TestFixture]
public class BotsTests
{
    /// <summary>
    /// How long the bots wait between walks in these tests.
    /// It is short, so that the tests see the bots walk within a few seconds.
    /// </summary>
    private static readonly TimeSpan WalkIntervalMin = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan WalkIntervalMax = TimeSpan.FromSeconds(2);

    [Test]
    public async Task Bots_JoinTheWorldTheyAreAimedAt_AndWalkAround()
    {
        const int numBots = 3;
        AdminApi.CreateWorldResponse world = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());

        using BotClientProcess bots = BotClientProcess.Start(numBots,
            $"--BotBehaviour:TargetWorldId={world.WorldId}",
            $"--BotBehaviour:WalkIntervalMin={WalkIntervalMin:c}",
            $"--BotBehaviour:WalkIntervalMax={WalkIntervalMax:c}",
            // Long enough that no bot's session ends, which would take its character out of the world, while the test is watching.
            "--Bot:ExpectedSessionDuration=00:10:00");

        try
        {
            // Every bot gets in: it connects, downloads the config, logs in and joins the world it was given.
            AdminApi.WorldDetails arrived = await AdminApi.WaitForWorldAsync(world.WorldId, map => map.Characters.Count >= numBots,
                $"{numBots} bots in the world", timeout: TimeSpan.FromSeconds(90));

            Assert.That(arrived.Characters, Has.Count.EqualTo(numBots), "no more than the bots started");
            Assert.That(arrived.Characters.Select(character => character.PlayerId), Is.Unique, "each bot is a player of its own");
            Assert.That(arrived.Characters.All(character => !character.IsAway), Is.True, "all connected");
            Assert.That(arrived.Characters.All(character => character.Name.Length > 0), Is.True, "each has a name");

            // Every bot walks: within a few walk intervals, each character has left the tile where it arrived, or is moving.
            Dictionary<string, (int X, int Y)> arrivedAt = arrived.Characters.ToDictionary(character => character.PlayerId, character => (character.X, character.Y));
            AdminApi.WorldDetails walking = await AdminApi.WaitForWorldAsync(world.WorldId,
                map => map.Characters.Count == numBots && map.Characters.All(character => character.IsMoving || (character.X, character.Y) != arrivedAt[character.PlayerId]),
                "every bot walking", timeout: WalkIntervalMax * 6 + TimeSpan.FromSeconds(10));

            Assert.That(walking.Characters.All(character => !character.IsAway), Is.True, "still connected while walking");
            Assert.That(bots.HasExited, Is.False, $"the bot client stopped while the test ran:{Environment.NewLine}{bots.Tail()}");
        }
        catch (Exception) when (bots.HasExited)
        {
            Assert.Fail($"The bot client stopped while the test ran (its log is {bots.LogPath}):{Environment.NewLine}{bots.Tail()}");
        }
    }

    /// <summary>
    /// Bots with item traffic turned on drop stacks of items on the ground, and pick up what the other bots drop.
    /// <list type="bullet">
    /// <item>A stack that one bot dropped leaves the ground long before it could expire.
    /// Another bot took it, because bots never pick up their own drops.</item>
    /// <item>The bot client reports pick-ups that reached a bot's inventory.</item>
    /// <item>The world refuses no drop, because the ground is far from its limit and the bots stay in the world.</item>
    /// <item>There is no error or desync.</item>
    /// </list>
    /// The intervals are short, and every stack in reach is picked up, so that it all happens within seconds.
    /// </summary>
    [Test]
    public async Task Bots_DropItems_AndPickUpWhatOtherBotsDropped()
    {
        const int numBots = 3;
        AdminApi.CreateWorldResponse world = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());

        using BotClientProcess bots = BotClientProcess.Start(numBots,
            $"--BotBehaviour:TargetWorldId={world.WorldId}",
            $"--BotBehaviour:WalkIntervalMin={WalkIntervalMin:c}",
            $"--BotBehaviour:WalkIntervalMax={WalkIntervalMax:c}",
            "--BotBehaviour:ItemTraffic=true",
            "--BotBehaviour:DropIntervalMin=00:00:01",
            "--BotBehaviour:DropIntervalMax=00:00:02",
            "--BotBehaviour:PickUpChance=1",
            "--BotBehaviour:SeekChance=0.5",
            "--BotBehaviour:ItemTallyInterval=00:00:02",
            "--Bot:ExpectedSessionDuration=00:10:00",
            // The bots pick their ids at random below this, so each bot is almost surely a new player, with the starter kit.
            // With the default range, five times the number of bots, they would often reuse the players of another test's bots.
            "--Bot:MaxBotId=1000000000");

        try
        {
            AdminApi.WorldDetails arrived = await AdminApi.WaitForWorldAsync(world.WorldId, map => map.Characters.Count >= numBots,
                $"{numBots} bots in the world", timeout: TimeSpan.FromSeconds(90));
            HashSet<string> botIds = arrived.Characters.Select(character => character.PlayerId).ToHashSet();

            // Record every stack seen on the ground, until one of them is gone before it could have expired.
            // That means that a bot took it.
            Dictionary<int, MapAdminApi.Stack> seen = new Dictionary<int, MapAdminApi.Stack>();
            MapAdminApi.Stack? taken = null;
            AdminApi.WorldDetails after = await AdminApi.WaitForWorldAsync(world.WorldId, map =>
            {
                DateTime now = DateTime.UtcNow;
                taken = seen.Values.FirstOrDefault(stack => map.GroundStacks.All(onGround => onGround.Id != stack.Id) && (stack.ExpiresAt == null || now < stack.ExpiresAt));
                foreach (MapAdminApi.Stack stack in map.GroundStacks)
                    seen[stack.Id] = stack;
                return taken != null;
            }, "a dropped stack picked up", timeout: TimeSpan.FromSeconds(60));

            Assert.That(seen.Values.Select(stack => stack.DroppedBy).Distinct(), Is.SubsetOf(botIds), "every stack was dropped by one of the bots");
            Assert.That(taken!.Count, Is.GreaterThan(0));
            Assert.That(after.Characters.Select(character => character.PlayerId), Is.EquivalentTo(botIds), "the bots are all still there");

            // The bot client's own counts show that a pick-up has reached an inventory, and that no drop was refused.
            BotClientProcess.ItemTallies tallies = await WaitForTalliesAsync(bots, tallies => tallies.PickUpsReceived > 0, "a pick-up received");
            Assert.That(tallies.ItemsReceived, Is.GreaterThanOrEqualTo(tallies.PickUpsReceived), "each pick-up brings at least one item");
            Assert.That(tallies.DropsSent, Is.GreaterThan(0));
            Assert.That(tallies.DropsLanded, Is.LessThanOrEqualTo(tallies.DropsSent));
            Assert.That(tallies.DropsRefused, Is.EqualTo(0), $"the ground is far below its limit and the bots are in the world: {tallies}");

            Assert.That(bots.HasExited, Is.False, $"the bot client stopped while the test ran:{Environment.NewLine}{bots.Tail()}");
            Assert.That(bots.CountLines(" ERR "), Is.EqualTo(0), $"errors in the bot client's log, {bots.LogPath}");
            Assert.That(bots.CountLines("PlayerChecksumMismatch"), Is.EqualTo(0), $"a player's model desynced, in {bots.LogPath}");
            Assert.That(bots.CountLines("timeline diverged"), Is.EqualTo(0), $"a world's timeline desynced, in {bots.LogPath}");
        }
        catch (Exception) when (bots.HasExited)
        {
            Assert.Fail($"The bot client stopped while the test ran (its log is {bots.LogPath}):{Environment.NewLine}{bots.Tail()}");
        }
    }

    /// <summary>
    /// Bots that drop and pick up (<c>BotBehaviour:Activity=DropAndPickUp</c>) on a short interval do it with a stack of their own,
    /// in one place.
    /// <list type="bullet">
    /// <item>Once the bots have settled, each of them stands still on one tile, and its stacks lie on that tile, one at a time.</item>
    /// <item>The bot client reports drops landing and pick-ups received over and over.</item>
    /// <item>Nothing is refused, taken by another bot or held back, and no bot walks to a stack.</item>
    /// <item>There is no error or desync.</item>
    /// </list>
    /// </summary>
    [Test]
    public async Task Bots_DropAndPickUp_TheirOwnStack_InOnePlace_OverAndOver()
    {
        const int numBots = 3;
        AdminApi.CreateWorldResponse world = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());

        using BotClientProcess bots = BotClientProcess.Start(numBots,
            $"--BotBehaviour:TargetWorldId={world.WorldId}",
            "--BotBehaviour:Activity=DropAndPickUp",
            "--BotBehaviour:DropAndPickUpInterval=00:00:00.200",
            "--BotBehaviour:ItemTallyInterval=00:00:02",
            "--Bot:ExpectedSessionDuration=00:10:00",
            // The bots pick their ids at random below this, so each bot is almost surely a new player, with the starter kit.
            // With the default range, five times the number of bots, they would often reuse the players of another test's bots.
            "--Bot:MaxBotId=1000000000");

        try
        {
            AdminApi.WorldDetails arrived = await AdminApi.WaitForWorldAsync(world.WorldId, map => map.Characters.Count >= numBots,
                $"{numBots} bots in the world", timeout: TimeSpan.FromSeconds(90));
            HashSet<string> botIds = arrived.Characters.Select(character => character.PlayerId).ToHashSet();

            // The bots start their cycles.
            // Each bot first makes one walk, which spreads the bots out from the spawn point, and then they all stand still.
            BotClientProcess.ItemTallies started = await WaitForTalliesAsync(bots, tallies => tallies.PickUpsReceived >= numBots, "the bots going round");
            AdminApi.WorldDetails settled = await WaitForStandingStillAsync(world.WorldId, TimeSpan.FromSeconds(3));
            Dictionary<string, (int X, int Y)> standing = settled.Characters.ToDictionary(character => character.PlayerId, character => (character.X, character.Y));

            // Watch the ground for a while: each bot's stacks lie where the bot stands, one at a time, and the bots don't move.
            int      stacksSeen = 0;
            DateTime watchUntil = DateTime.UtcNow + TimeSpan.FromSeconds(8);
            while (DateTime.UtcNow < watchUntil)
            {
                AdminApi.WorldDetails map = await AdminApi.GetWorldAsync(world.WorldId);
                Assert.That(map.Characters.Select(character => (character.PlayerId, character.X, character.Y, character.IsMoving)),
                    Is.EquivalentTo(standing.Select(entry => (entry.Key, entry.Value.X, entry.Value.Y, false))), "the bots stand where they settled");
                foreach (IGrouping<string, MapAdminApi.Stack> ofOneBot in map.GroundStacks.GroupBy(stack => stack.DroppedBy))
                {
                    Assert.That(botIds, Does.Contain(ofOneBot.Key), "every stack is a bot's");
                    Assert.That(ofOneBot.Count(), Is.EqualTo(1), $"one stack of {ofOneBot.Key} at a time: {string.Join(", ", ofOneBot)}");
                    Assert.That((ofOneBot.Single().X, ofOneBot.Single().Y), Is.EqualTo(standing[ofOneBot.Key]), "on the tile its bot stands on");
                }
                stacksSeen += map.GroundStacks.Count;
                await Task.Delay(100);
            }
            Assert.That(stacksSeen, Is.GreaterThan(0), "the stacks were seen on the ground now and then");

            // The bot client's counts show drops landing and pick-ups received over and over, and nothing going wrong.
            BotClientProcess.ItemTallies tallies = await WaitForTalliesAsync(bots, tallies => tallies.At > started.At + TimeSpan.FromSeconds(8), "a report after the watch");
            Assert.That(tallies.PickUpsReceived - started.PickUpsReceived, Is.GreaterThanOrEqualTo(numBots * 5), $"several rounds each in eight seconds: {started} then {tallies}");
            Assert.That(tallies.DropsLanded, Is.GreaterThanOrEqualTo(tallies.PickUpsReceived), "each pick-up a stack that landed");
            Assert.That(tallies.DropsSent - tallies.DropsLanded, Is.InRange(0, numBots), "at most one drop of each bot on its way");
            Assert.That(tallies.ItemsReceived, Is.EqualTo(tallies.PickUpsReceived), "one item at a time, the default count");
            Assert.That((tallies.DropsRefused, tallies.DropsHeldBack, tallies.PickUpsRefused, tallies.StacksTaken, tallies.Seeks), Is.EqualTo((0L, 0L, 0L, 0L, 0L)),
                $"nothing refused, held back, taken or walked to: {tallies}");

            Assert.That(bots.HasExited, Is.False, $"the bot client stopped while the test ran:{Environment.NewLine}{bots.Tail()}");
            Assert.That(bots.CountLines(" ERR "), Is.EqualTo(0), $"errors in the bot client's log, {bots.LogPath}");
            Assert.That(bots.CountLines("PlayerChecksumMismatch"), Is.EqualTo(0), $"a player's model desynced, in {bots.LogPath}");
            Assert.That(bots.CountLines("timeline diverged"), Is.EqualTo(0), $"a world's timeline desynced, in {bots.LogPath}");
        }
        catch (Exception) when (bots.HasExited)
        {
            Assert.Fail($"The bot client stopped while the test ran (its log is {bots.LogPath}):{Environment.NewLine}{bots.Tail()}");
        }
    }

    /// <summary>
    /// Bots farm, use the merchant and chat.
    /// They run their errands twenty times as often as by default (<c>BotBehaviour:ErrandPace</c>), on the stack's short timings, so
    /// that each errand comes due every few seconds.
    /// <list type="bullet">
    /// <item>The bots buy allotments, plant on them and harvest what ripens, as the admin API's map of the world shows.</item>
    /// <item>The bot client reports sales to the merchant, and lines of chat said by one bot and heard by the others.</item>
    /// <item>The admin API's view of the world's chat has the bots' lines, each under the bot that said it.</item>
    /// <item>There is no error or desync.</item>
    /// </list>
    /// The bots run every errand, as by default, so they also trade with each other now and then, but the test doesn't wait for a
    /// trade.
    /// Here the bots wander and walk off on their errands, so whether two of them stand still near each other when a trade comes due is
    /// a matter of luck.
    /// <see cref="Bots_TradeWithEachOther"/> tests trading instead.
    /// <para>
    /// The server's consistency checks run for the bots' players, because the server is a local one, and log any illegal state
    /// modification that they find in the server's log. The test fails on errors in the bot client's log only.
    /// </para>
    /// </summary>
    [Test]
    public async Task Bots_FarmUseTheMerchantAndChat()
    {
        const int numBots = 3;
        AdminApi.CreateWorldResponse world = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());

        using BotClientProcess bots = BotClientProcess.Start(numBots,
            $"--BotBehaviour:TargetWorldId={world.WorldId}",
            $"--BotBehaviour:WalkIntervalMin={WalkIntervalMin:c}",
            $"--BotBehaviour:WalkIntervalMax={WalkIntervalMax:c}",
            "--BotBehaviour:ErrandPace=20",
            "--BotBehaviour:ItemTallyInterval=00:00:02",
            "--Bot:ExpectedSessionDuration=00:10:00",
            // The bots pick their ids at random below this, so each bot is almost surely a new player, with the starter kit.
            // With the default range, five times the number of bots, they would often reuse the players of another test's bots.
            "--Bot:MaxBotId=1000000000");

        try
        {
            AdminApi.WorldDetails arrived = await AdminApi.WaitForWorldAsync(world.WorldId, map => map.Characters.Count >= numBots,
                $"{numBots} bots in the world", timeout: TimeSpan.FromSeconds(90));
            HashSet<string> botIds = arrived.Characters.Select(character => character.PlayerId).ToHashSet();

            // Farming, on the world's map: record every crop seen, until one is gone while its planter still owns the allotment it grew on.
            // That crop was harvested, because only the owner harvests a crop, and the only other thing that takes one is a sale of
            // the allotment, which bots don't make.
            MapLayoutInfo layout = (await E2EConfig.MapOfWorldAsync(world.WorldId)).Layout;
            Dictionary<(int X, int Y, DateTime PlantedAt), MapAdminApi.Crop> seen = new Dictionary<(int, int, DateTime), MapAdminApi.Crop>();
            MapAdminApi.Crop?     harvested = null;
            AdminApi.WorldDetails farmed    = await AdminApi.WaitForWorldAsync(world.WorldId, map =>
            {
                foreach (MapAdminApi.Crop crop in map.Crops)
                    seen[(crop.X, crop.Y, crop.PlantedAt)] = crop;
                harvested = seen.Values.FirstOrDefault(crop => !map.Crops.Any(now => (now.X, now.Y, now.PlantedAt) == (crop.X, crop.Y, crop.PlantedAt))
                    && OwnerOf(layout, map, crop.X, crop.Y) == crop.PlantedBy);
                return harvested != null;
            }, "a bot's crop harvested", timeout: TimeSpan.FromSeconds(120));

            List<string> owners = farmed.Allotments.Where(allotment => allotment.OwnerId != null).Select(allotment => allotment.OwnerId!).ToList();
            Assert.That(owners, Is.Not.Empty.And.SubsetOf(botIds), "the bots bought allotments");
            Assert.That(owners, Is.Unique, "one allotment each in a world");
            Assert.That(seen.Values.Select(crop => crop.PlantedBy).Distinct(), Is.SubsetOf(owners), "each crop planted by the owner of its allotment");
            Assert.That(seen.Values.All(crop => OwnerOf(layout, farmed, crop.X, crop.Y) == crop.PlantedBy), Is.True, "on the allotment of the bot that planted it");

            // The rest, from the bot client's report: sales to the merchant, chat said and heard.
            BotClientProcess.ErrandTallies errands = await WaitForErrandsAsync(bots,
                errands => errands.Sales > 0 && errands.ChatSaid > 0 && errands.ChatHeard > 0 && errands.Harvests > 0,
                "a sale, a harvest, and chat said and heard", timeout: TimeSpan.FromSeconds(120));
            Assert.That(errands.AllotmentsBought, Is.GreaterThanOrEqualTo(owners.Count), $"{errands}");
            Assert.That(errands.Plantings, Is.GreaterThanOrEqualTo(errands.Harvests), $"{errands}");
            Assert.That(errands.ItemsSold, Is.GreaterThanOrEqualTo(errands.Sales), $"{errands}");

            // The bots' lines are in the world's chat as the operators' dashboard reads it, each under the bot that said it.
            List<ChatAdminApi.Message> said = (await AdminApi.GetWorldAsync(world.WorldId)).Chat.Messages.Where(message => !message.IsSystemLine).ToList();
            Assert.That(said, Is.Not.Empty, "the bots' lines in the world's chat");
            Assert.That(said.Select(message => message.SenderId).Distinct(), Is.SubsetOf(botIds));

            Assert.That(bots.HasExited, Is.False, $"the bot client stopped while the test ran:{Environment.NewLine}{bots.Tail()}");
            Assert.That(bots.CountLines(" ERR "), Is.EqualTo(0), $"errors in the bot client's log, {bots.LogPath}");
            Assert.That(bots.CountLines("PlayerChecksumMismatch"), Is.EqualTo(0), $"a player's model desynced, in {bots.LogPath}");
            Assert.That(bots.CountLines("timeline diverged"), Is.EqualTo(0), $"a world's timeline desynced, in {bots.LogPath}");
        }
        catch (Exception) when (bots.HasExited)
        {
            Assert.Fail($"The bot client stopped while the test ran (its log is {bots.LogPath}):{Environment.NewLine}{bots.Tail()}");
        }
    }

    /// <summary>
    /// Bots that run only the trade errand (<c>BotBehaviour:Errands</c>) propose trades to each other, accept them and complete them.
    /// <list type="bullet">
    /// <item>The bot client reports trades proposed, accepted and completed.</item>
    /// <item>The bots run no other errand: they buy no allotment, place no order at the merchant, say nothing in the chat and dig
    /// nowhere.</item>
    /// <item>There is no error or desync.</item>
    /// </list>
    /// <para>
    /// The bots are set up to meet at once.
    /// A bot proposes a trade only to another bot that stands still within 12 steps of it (<c>BotErrands.TradeSeekRadius</c>), and all
    /// of them arrive at the world's spawn point.
    /// So they don't wander: each bot makes one walk as it arrives, which here takes it at most a tile from the spawn point
    /// (<c>WalkRadius</c> 1), and then waits ten minutes before its next walk.
    /// They run the trade errand a hundred times as often as by default (<c>ErrandPace</c>), so that it comes due within a few seconds
    /// of their arrival, and again every few seconds.
    /// Each bot is a new player, with the starter kit, which has coins and seeds beyond what a bot keeps, so it has something to trade.
    /// </para>
    /// </summary>
    [Test]
    public async Task Bots_TradeWithEachOther()
    {
        const int numBots = 3;
        AdminApi.CreateWorldResponse world = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());

        using BotClientProcess bots = BotClientProcess.Start(numBots,
            $"--BotBehaviour:TargetWorldId={world.WorldId}",
            "--BotBehaviour:Errands=Trade",
            "--BotBehaviour:ErrandPace=100",
            "--BotBehaviour:WalkRadius=1",
            "--BotBehaviour:WalkIntervalMin=00:10:00",
            "--BotBehaviour:WalkIntervalMax=00:10:00",
            "--BotBehaviour:ItemTallyInterval=00:00:02",
            "--Bot:ExpectedSessionDuration=00:10:00",
            // The bots pick their ids at random below this, so each bot is almost surely a new player, with the starter kit.
            // With the default range, five times the number of bots, they would often reuse the players of another test's bots.
            "--Bot:MaxBotId=1000000000");

        try
        {
            await AdminApi.WaitForWorldAsync(world.WorldId, map => map.Characters.Count >= numBots, $"{numBots} bots in the world", timeout: TimeSpan.FromSeconds(90));
            DateTime arrivedAt = DateTime.UtcNow;

            BotClientProcess.ErrandTallies errands = await WaitForErrandsAsync(bots, errands => errands.TradesCompleted > 0, "a trade completed", timeout: TimeSpan.FromSeconds(30));
            Assert.That(errands.TradesProposed, Is.GreaterThan(0), $"{errands}");
            Assert.That(errands.TradesAccepted, Is.GreaterThan(0), $"{errands}");
            Assert.That((errands.AllotmentsBought, errands.Plantings, errands.Sales, errands.Purchases, errands.Handouts, errands.ChatSaid, errands.Digs),
                Is.EqualTo((0L, 0L, 0L, 0L, 0L, 0L, 0L)), $"no other errand: {errands}");
            TestContext.Progress.WriteLine(FormattableString.Invariant($"A trade completed {(errands.At - arrivedAt).TotalSeconds:0.0} s after the bots arrived: {errands}"));

            Assert.That(bots.HasExited, Is.False, $"the bot client stopped while the test ran:{Environment.NewLine}{bots.Tail()}");
            Assert.That(bots.CountLines(" ERR "), Is.EqualTo(0), $"errors in the bot client's log, {bots.LogPath}");
            Assert.That(bots.CountLines("PlayerChecksumMismatch"), Is.EqualTo(0), $"a player's model desynced, in {bots.LogPath}");
            Assert.That(bots.CountLines("timeline diverged"), Is.EqualTo(0), $"a world's timeline desynced, in {bots.LogPath}");
        }
        catch (Exception) when (bots.HasExited)
        {
            Assert.Fail($"The bot client stopped while the test ran (its log is {bots.LogPath}):{Environment.NewLine}{bots.Tail()}");
        }
    }

    /// <summary>
    /// Bots buy shovels from the merchant with the coins they have spare, and find a treasure that an operator buries near one of them
    /// with the admin API.
    /// The bots find the treasure from its hint alone, because the treasure's tile is a secret that only the server knows.
    /// <para>
    /// The bots run their errands thirty times as often as by default.
    /// Every bot hunts every treasure (<c>BotBehaviour:TreasureHuntChance</c> 1), because at the default chance it can happen that no
    /// bot hunts it, which would fail the test.
    /// </para>
    /// <para>
    /// The bot client reports tiles dug and the find, with no dig refused.
    /// The treasure has left the world, and there is no error or desync.
    /// </para>
    /// </summary>
    [Test]
    public async Task Bots_BuyShovels_AndFindATreasureAnOperatorBuries()
    {
        const int numBots = 3;
        AdminApi.CreateWorldResponse world = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());

        using BotClientProcess bots = BotClientProcess.Start(numBots,
            $"--BotBehaviour:TargetWorldId={world.WorldId}",
            $"--BotBehaviour:WalkIntervalMin={WalkIntervalMin:c}",
            $"--BotBehaviour:WalkIntervalMax={WalkIntervalMax:c}",
            "--BotBehaviour:ErrandPace=30",
            "--BotBehaviour:TreasureHuntChance=1",
            "--BotBehaviour:ItemTallyInterval=00:00:02",
            "--Bot:ExpectedSessionDuration=00:10:00",
            // The bots pick their ids at random below this, so each bot is almost surely a new player, with the starter kit.
            // With the default range, five times the number of bots, they would often reuse the players of another test's bots.
            "--Bot:MaxBotId=1000000000");

        try
        {
            await AdminApi.WaitForWorldAsync(world.WorldId, map => map.Characters.Count >= numBots, $"{numBots} bots in the world", timeout: TimeSpan.FromSeconds(90));
            DateTime arrivedAt = DateTime.UtcNow;
            BotClientProcess.ErrandTallies shovels = await WaitForErrandsAsync(bots, errands => errands.ShovelsBought > 0, "a shovel bought", timeout: TimeSpan.FromSeconds(120));
            Assert.That(shovels.TreasuresFound + shovels.Digs, Is.EqualTo(0), $"nothing to dig for yet: {shovels}");

            // An operator buries a treasure as near a bot as the map allows.
            // The bots are told only the hint, and the part of the world that the treasure is in.
            MapAdminApi.Character     near     = (await AdminApi.GetWorldAsync(world.WorldId)).Characters.First();
            TreasureAdminApi.Treasure treasure = await TreasureAdminApi.BuryAsync(world.WorldId, new TreasureAdminApi.Tile(near.X, near.Y));
            Assert.That(treasure.IsBuried, Is.True);
            DateTime buriedAt = DateTime.UtcNow;

            BotClientProcess.ErrandTallies found = await WaitForErrandsAsync(bots, errands => errands.TreasuresFound > 0, "the treasure found", timeout: TimeSpan.FromSeconds(120));
            TreasureAdminApi.Treasure      after = (await AdminApi.GetWorldAsync(world.WorldId)).Treasure;
            Assert.That(after.IsBuried, Is.False, "it has left the ground");
            Assert.That(found.TreasuresFound, Is.EqualTo(1), $"{found}");
            Assert.That(found.Digs, Is.GreaterThanOrEqualTo(found.TreasuresFound), $"{found}");
            Assert.That(found.NotDug, Is.EqualTo(0), $"no dig refused: {found}");
            Assert.That(found.ShovelsBought, Is.LessThanOrEqualTo(numBots), $"one shovel each at most: {found}");
            TestContext.Progress.WriteLine($"A shovel bought {(shovels.At - arrivedAt).TotalSeconds:0} s after the bots arrived; the treasure found {(found.At - buriedAt).TotalSeconds:0} s after its burial, after {found.Digs} digs");

            Assert.That(bots.HasExited, Is.False, $"the bot client stopped while the test ran:{Environment.NewLine}{bots.Tail()}");
            Assert.That(bots.CountLines(" ERR "), Is.EqualTo(0), $"errors in the bot client's log, {bots.LogPath}");
            Assert.That(bots.CountLines("PlayerChecksumMismatch"), Is.EqualTo(0), $"a player's model desynced, in {bots.LogPath}");
            Assert.That(bots.CountLines("timeline diverged"), Is.EqualTo(0), $"a world's timeline desynced, in {bots.LogPath}");
        }
        catch (Exception) when (bots.HasExited)
        {
            Assert.Fail($"The bot client stopped while the test ran (its log is {bots.LogPath}):{Environment.NewLine}{bots.Tail()}");
        }
    }

    /// <summary>
    /// Returns who owns the allotment that the tile (<paramref name="x"/>, <paramref name="y"/>) is on, or null for open ground or a
    /// vacant allotment.
    /// </summary>
    private static string? OwnerOf(MapLayoutInfo layout, AdminApi.WorldDetails world, int x, int y)
    {
        AllotmentId? allotment = layout.TryGetAllotmentAt(new IntVector2(x, y));
        return allotment == null ? null : world.Allotments.Single(item => item.Label == allotment.Value).OwnerId;
    }

    /// <summary>
    /// The bot client reloads the bots' options from a changed options file while the bots run.
    /// <list type="bullet">
    /// <item>Walking bots (with no item traffic) switch to dropping and picking up, and stand still; then they switch back to
    /// walking.</item>
    /// <item>The bot client logs each change once.</item>
    /// <item>A value that the options refuse is logged as an error, and changes nothing.</item>
    /// </list>
    /// </summary>
    [Test]
    public async Task Bots_TakeUpAChangedOptionsFile_WhileTheyRun()
    {
        const int numBots = 2;
        AdminApi.CreateWorldResponse world = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        string optionsFile = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"bot-options-{Guid.NewGuid():N}.yaml");
        string walking     = $"BotBehaviour:\n  Activity: Wander\n  ItemTraffic: false\n  WalkIntervalMin: {WalkIntervalMin:c}\n  WalkIntervalMax: {WalkIntervalMax:c}\n  ItemTallyInterval: 00:00:02\n";
        WriteOptions(optionsFile, walking);

        using BotClientProcess bots = BotClientProcess.StartWithOptionsFile(numBots, optionsFile,
            $"--BotBehaviour:TargetWorldId={world.WorldId}",
            "--Bot:ExpectedSessionDuration=00:10:00",
            "--Bot:MaxBotId=1000000000");

        try
        {
            await AdminApi.WaitForWorldAsync(world.WorldId, map => map.Characters.Count >= numBots, $"{numBots} bots in the world", timeout: TimeSpan.FromSeconds(90));
            await WaitForEveryBotWalkingAsync(world.WorldId, numBots);
            Assert.That(bots.CountLines("Bot behaviour: Activity=Wander"), Is.EqualTo(1), "the options as the bot client started");

            // Switch to dropping and picking up: the change is logged once, the bots stop walking, and pick-ups come in.
            await RewriteOptionsAsync(bots, optionsFile, walking.Replace("Activity: Wander", "Activity: DropAndPickUp") + "  DropAndPickUpInterval: 00:00:00.200\n");
            await WaitForLogAsync(bots, "Bot behaviour changed: Activity=DropAndPickUp", 1);
            BotClientProcess.ItemTallies tallies = await WaitForTalliesAsync(bots, tallies => tallies.PickUpsReceived >= numBots * 3, "pick-ups after the switch");
            Assert.That(tallies.Seeks, Is.EqualTo(0), "no item traffic while walking");
            await AdminApi.WaitForWorldAsync(world.WorldId, map => map.Characters.All(character => !character.IsMoving), "every bot standing still");

            // Switch back to walking.
            await RewriteOptionsAsync(bots, optionsFile, walking);
            await WaitForLogAsync(bots, "Bot behaviour changed: Activity=Wander", 1);
            await WaitForEveryBotWalkingAsync(world.WorldId, numBots);

            // A value that the options refuse is logged as an error, and the bots keep walking as they were.
            await RewriteOptionsAsync(bots, optionsFile, walking.Replace("Activity: Wander", "Activity: DropAndPickUp") + "  DropAndPickUpCount: 0\n");
            await WaitForLogAsync(bots, "Failed to update RuntimeOptions", 1, timeout: TimeSpan.FromSeconds(30));
            Assert.That(bots.CountLines("Bot behaviour changed"), Is.EqualTo(2), "no change took");
            await WaitForEveryBotWalkingAsync(world.WorldId, numBots);

            Assert.That(bots.HasExited, Is.False, $"the bot client stopped while the test ran:{Environment.NewLine}{bots.Tail()}");
            Assert.That(bots.CountLines(" ERR "), Is.EqualTo(1), $"the one error is the refused value's, in {bots.LogPath}");
            Assert.That(bots.CountLines("PlayerChecksumMismatch"), Is.EqualTo(0), $"a player's model desynced, in {bots.LogPath}");
            Assert.That(bots.CountLines("timeline diverged"), Is.EqualTo(0), $"a world's timeline desynced, in {bots.LogPath}");
        }
        catch (Exception) when (bots.HasExited)
        {
            Assert.Fail($"The bot client stopped while the test ran (its log is {bots.LogPath}):{Environment.NewLine}{bots.Tail()}");
        }
    }

    /// <summary>
    /// Rewrites the options file of a running bot client, and waits until the bot client's options registry reacts.
    /// Any line that the registry logs counts: the update, or the warnings and the error about a refused value.
    /// </summary>
    private static async Task RewriteOptionsAsync(BotClientProcess bots, string path, string yaml)
    {
        const string RegistryLines = "RuntimeOptionsRegistry]";
        int before = bots.CountLines(RegistryLines);
        // The registry learns of the change from a file system notification, which can be lost when the machine is busy, as it is
        // during the trimmed gate.
        // So if the registry doesn't react to a write within a few seconds, the file is written again.
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            WriteOptions(path, yaml);
            DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (DateTime.UtcNow < giveUpAt)
            {
                if (bots.CountLines(RegistryLines) > before)
                    return;
                await Task.Delay(250);
            }
            TestContext.Progress.WriteLine($"The bot client didn't react to options write {attempt} within 5 s; writing again.");
        }
        throw new TimeoutException($"The bot client's options registry never reacted to the rewritten {path}; its log is {bots.LogPath}");
    }

    /// <summary>
    /// Writes <paramref name="yaml"/> to <paramref name="path"/> atomically, by writing a temporary file and renaming it, so that the
    /// bot client never reloads half a file.
    /// </summary>
    private static void WriteOptions(string path, string yaml)
    {
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, yaml);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>
    /// Waits until no character in the world has moved for <paramref name="still"/>, and returns the map at that point.
    /// </summary>
    private static async Task<AdminApi.WorldDetails> WaitForStandingStillAsync(string worldId, TimeSpan still)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        string   last     = "";
        DateTime since    = DateTime.UtcNow;
        while (true)
        {
            AdminApi.WorldDetails map   = await AdminApi.GetWorldAsync(worldId);
            string                where = string.Join(" ", map.Characters.OrderBy(character => character.PlayerId).Select(character => $"{character.PlayerId}@{character.X},{character.Y}{(character.IsMoving ? "~" : "")}"));
            if (where != last || map.Characters.Any(character => character.IsMoving))
            {
                last  = where;
                since = DateTime.UtcNow;
            }
            else if (DateTime.UtcNow - since >= still)
                return map;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out waiting for the characters to stand still on the map of {worldId}; last: {where}");
            await Task.Delay(250);
        }
    }

    /// <summary>
    /// Waits until every bot has walked, meaning that each character has been seen moving, or away from where it first stood.
    /// </summary>
    private static async Task WaitForEveryBotWalkingAsync(string worldId, int numBots)
    {
        Dictionary<string, (int X, int Y)> first = (await AdminApi.GetWorldAsync(worldId)).Characters.ToDictionary(character => character.PlayerId, character => (character.X, character.Y));
        HashSet<string> walked = new HashSet<string>();
        await AdminApi.WaitForWorldAsync(worldId, map =>
        {
            foreach (MapAdminApi.Character character in map.Characters)
            {
                if (character.IsMoving || (first.TryGetValue(character.PlayerId, out (int X, int Y) at) && at != (character.X, character.Y)))
                    walked.Add(character.PlayerId);
            }
            return walked.Count >= numBots;
        }, "every bot walking", timeout: WalkIntervalMax * 6 + TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Waits until the bot client's log has at least <paramref name="count"/> lines that contain <paramref name="text"/>.
    /// </summary>
    private static async Task WaitForLogAsync(BotClientProcess bots, string text, int count, TimeSpan? timeout = null)
    {
        DateTime giveUpAt = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (bots.CountLines(text) < count)
        {
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out waiting for '{text}' in the bot client's log, {bots.LogPath}");
            await Task.Delay(250);
        }
    }

    /// <summary>
    /// Waits until the bot client's report of its errands satisfies <paramref name="condition"/>, and returns that report.
    /// </summary>
    private static async Task<BotClientProcess.ErrandTallies> WaitForErrandsAsync(BotClientProcess bots, Func<BotClientProcess.ErrandTallies, bool> condition, string what, TimeSpan timeout)
    {
        DateTime giveUpAt = DateTime.UtcNow + timeout;
        while (true)
        {
            if (bots.LastErrandTallies is BotClientProcess.ErrandTallies errands && condition(errands))
                return errands;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out waiting for {what} in the bot client's report; the last was: {bots.LastErrandTallies?.ToString() ?? "none"}");
            await Task.Delay(250);
        }
    }

    /// <summary>
    /// Waits until the bot client's report of its item traffic satisfies <paramref name="condition"/>, and returns that report.
    /// </summary>
    private static async Task<BotClientProcess.ItemTallies> WaitForTalliesAsync(BotClientProcess bots, Func<BotClientProcess.ItemTallies, bool> condition, string what)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (true)
        {
            if (bots.LastItemTallies is BotClientProcess.ItemTallies tallies && condition(tallies))
                return tallies;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out waiting for {what} in the bot client's report; the last was: {bots.LastItemTallies?.ToString() ?? "none"}");
            await Task.Delay(250);
        }
    }
}
