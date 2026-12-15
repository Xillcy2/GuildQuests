using System.Globalization;
using System.Numerics;
using GuildQuests;
using GuildQuests.Core;
using GuildQuests.Game;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Data.World;

namespace GuildQuestsTools;

static class HqPackage
{
    const string HqRecord = "1-cross house kenshi shape.mod";
    const string HqFile = "Bounty Hunter Hq.mod";

    public static int Run(string source, string output, string placements, bool draft)
    {
        var world = GameData.Load();
        var baseGame = GameData.LoadBaseGame();
        var shell = baseGame.Db.Find(HqRecord) ?? throw new InvalidDataException("Load the Bounty Hunter HQ geometry first.");
        var original = PublishedSpots.Read(source);
        var checkedSpots = ReadPlacements(placements);
        var selected = draft ? original.ToDictionary(p => p.Key, p => checkedSpots.GetValueOrDefault(p.Key, p.Value)) : checkedSpots;
        if (selected.Count != Sites.Count || original.Count != Sites.Count)
            throw new InvalidDataException($"Expected {Sites.Count} original and selected offices. Found {original.Count} and {selected.Count}.");
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException($"Build output must be empty: {output}");
        Directory.CreateDirectory(output);
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(output, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to, overwrite: true);
        }
        var filePath = Path.Combine(output, Ids.File);
        var fileData = FcsReader.ReadFile(filePath);
        if (!fileData.Dependencies.Contains(HqFile, StringComparer.OrdinalIgnoreCase)) fileData.Dependencies.Add(HqFile);
        HashSet<string> officeRecords = [..Ids.Houses, ..Ids.SiteHouses];
        for (int i = 0; i < fileData.Records.Count; i++)
        {
            var old = fileData.Records[i];
            if (!officeRecords.Contains(old.StringId)) continue;
            var hq = Fcs.Copy(shell, old.StringId, old.Name);
            hq.Bools["creates player town"] = false;
            hq.Strings["Description"] = old.Strings["Description"];
            fileData.Records[i] = hq;
        }
        foreach (var record in fileData.Records)
            foreach (var key in record.Strings.Keys.ToArray())
                record.Strings[key] = record.Strings[key]
                    .Replace("The trial floor is upstairs.", "The trial floor is off the public level.")
                    .Replace("Every guild has a trial floor upstairs.", "Every guild has a trial floor.")
                    .Replace("only three at a time go up", "only three at a time enter")
                    .Replace("tested in work go up", "tested in work may enter");
        if (RpgClassesCompat.Locate(world.Install) is { } rpg)
        {
            var plan = RpgClassesCompat.Read(rpg, baseGame);
            var staff = plan.Residents.Select(r => r.Squad).ToHashSet(StringComparer.Ordinal);
            var records = fileData.Records.ToDictionary(r => r.StringId, StringComparer.Ordinal);
            int removed = 0;
            foreach (var town in world.Db.Records.Values.Where(r => r.Type == RecordTypes.TOWN))
            {
                foreach (var member in town.GetReferences("residents").Where(r => staff.Contains(r.TargetStringId)))
                {
                    if (!records.TryGetValue(town.StringId, out var edit))
                    {
                        edit = Fcs.Edit(town);
                        records.Add(town.StringId, edit);
                        fileData.Records.Add(edit);
                    }
                    if (!edit.References.TryGetValue("residents", out var refs))
                        edit.References["residents"] = refs = [];
                    refs.RemoveAll(r => r.TargetStringId == member.TargetStringId);
                    refs.Add(RpgClassesCompat.RemovedResident(member.TargetStringId));
                    removed++;
                }
            }
            Console.WriteLine($"Cleared {removed} RPG Classes guild staff references in the active town layers.");
        }
        foreach (var staffId in Ids.GuildStaff.Append(Ids.SquadStaff))
        {
            var staff = fileData.Records.Single(r => r.StringId == staffId);
            staff.Set("squad", (Ids.Guard, 4, 4, 0), (Ids.Adventurer, 6, 6, 0), (Ids.Veteran, 1, 1, 0));
            staff.Set("squad2", (Ids.Elite, 2, 2, 0));
        }
        FcsWriter.WriteFile(fileData, filePath);

        var levelDir = Path.Combine(output, "leveldata");
        RewriteInteriors(baseGame, levelDir);
        RewriteZones(world, baseGame, levelDir, selected);
        var generated = GameData.Load(filePath, baseGame: false);
        var built = generated.World.Buildings().ToList();
        var count = built.Count(b => Sites.NumberOf(b.InstanceId) >= 0);
        var duplicate = built.Where(b => b.InstanceId.EndsWith("-KenshiRPGClasses-INGAME", StringComparison.Ordinal)
            && b.BuildingId.Contains("KenshiRPGClasses", StringComparison.OrdinalIgnoreCase))
            .Where(b => generated.Db.Find(b.BuildingId)?.Name.Contains("guild", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();
        Console.WriteLine($"Merged world: {count} guild offices and {duplicate.Count} RPG Classes guild buildings");
        foreach (var b in duplicate) Console.WriteLine($"remaining RPG guild {b.InstanceId} {b.BuildingId} {b.Zone} {b.Position}");
        if (count != Sites.Count) return 3;
        SeatStaff(generated, levelDir);
        generated = GameData.Load(filePath);
        var walk = new HallWalk(generated);
        bool hallsOk = true;
        for (int i = 0; i < Sites.Count; i++)
        {
            var hall = walk.Test(i);
            Console.WriteLine($"hall {i + 1:00}: {hall.Spots} quest board and staff access points; {string.Join(", ", hall.Cut)}");
            hallsOk &= hall.Spots >= 2 && hall.Ok;
        }
        var measured = new TrialFloors(generated);
        var floors = new List<TrialFloors.Measured>();
        var styles = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(source, "trialfloors.json")));
        foreach (var entry in styles.RootElement.GetProperty("sites").EnumerateArray())
        {
            int i = entry.GetProperty("site").GetInt32();
            var style = Enum.Parse<ExaminerStyle>(entry.GetProperty("style").GetString()!);
            if (measured.Measure(i, style, out string? problem) is { } floor)
            {
                floors.Add(floor);
                Console.WriteLine($"trial {i + 1}: {(floor.FloorY < 0 ? "basement" : "upstairs")}, {floor.OpenArea:0} m²");
            }
            else Console.WriteLine($"trial {i + 1}: {problem}");
        }
        TrialFloors.Write(output, floors);
        return hallsOk && floors.Count == Sites.Count && duplicate.Count == 0 ? 0 : 2;
    }

    static Dictionary<int, PublishedSpots.Spot> ReadPlacements(string file)
    {
        var result = new Dictionary<int, PublishedSpots.Spot>();
        foreach (string line in File.ReadLines(file).Where(l => l.StartsWith("SELECT ", StringComparison.Ordinal)))
        {
            var p = line.Split(' ');
            int n = int.Parse(p[1], CultureInfo.InvariantCulture) - 1;
            result.Add(n, new(double.Parse(p[2], CultureInfo.InvariantCulture), double.Parse(p[3], CultureInfo.InvariantCulture),
                double.Parse(p[4], CultureInfo.InvariantCulture), Ids.SiteHouses[n]));
        }
        return result;
    }

    static void RewriteInteriors(GameData baseGame, string levelDir)
    {
        string file = Path.Combine(levelDir, "interiors.level");
        var data = FcsReader.ReadFile(file);
        var states = data.Records.ToDictionary(r => r.StringId, StringComparer.Ordinal);
        var removed = new HashSet<string>(StringComparer.Ordinal);
        var rooms = new HallRooms(baseGame);
        var pieces = new HallBuilder(baseGame, rooms);
        var layouts = data.Records.Where(r => r.Strings.TryGetValue("associated building", out string? id)
            && Array.IndexOf(Ids.SiteHouses, id) >= 0).ToArray();
        var allFurniture = layouts.SelectMany(r => r.Instances).Select(i => i.Target).Distinct().ToArray();
        foreach (var layout in layouts)
        {
            int index = Array.IndexOf(Ids.SiteHouses, layout.Strings["associated building"]);
            var original = layout.Instances.ToArray();
            var board = original.Single(i => i.Target == Ids.SiteBoards[index]);
            var posts = original.Where(i => baseGame.Db.Find(i.Target)?.GetBool("is node") == true).ToArray();
            var front = posts.First(i => baseGame.Db.Find(i.Target)!.GetInt("node type") == 0);
            var guard = posts.Where(i => baseGame.Db.Find(i.Target)!.GetInt("node type") is 1 or 2).ToArray();
            int variants = index % 4;
            int receptionX = 127, receptionZ = index % 2 == 0 ? 58 : 96;
            layout.Instances.Clear();
            Place(board, receptionX, receptionZ);
            Place(front, receptionX - 42, receptionZ - 12);
            for (int n = 0; n < 15; n++)
            {
                var node = guard[n % guard.Length];
                var post = n < guard.Length ? node : new FcsInstance
                    { Id = $"{data.NextId++}-GuildQuests-INGAME", Target = node.Target };
                Place(post, 85 - 38 * (n % 6), 27 - 70 * (n / 6));
            }
            var local = original.Select(i => i.Target).Distinct().ToArray();
            var preferences = local.Concat(allFurniture).Distinct()
                .Select(id => (Id: id, Record: baseGame.Db.Find(id), Box: pieces.BoxOf(id)))
                .Where(p => p.Record is { } r && r.GetBool("is interior furniture") && !r.GetBool("is node")
                    && !r.GetBool("links together") && !r.GetBool("ceiling placement") &&
                    (pieces.HoldsStock(p.Id) || rooms.HasLight(r) || rooms.FunctionOf(r) is -1 or 0 or 5 or 6 or 7 or 12))
                .Where(p => p.Box is { Width: > 1 and <= 48, Depth: > 1 and <= 44, MaxY: <= 50, MinY: >= -6 })
                .ToArray();
            var random = new Random(8203 + index);
            var selection = preferences.OrderByDescending(p => local.Contains(p.Id)).ThenBy(p => random.Next()).ToArray();
            var stock = selection.Where(p => pieces.HoldsStock(p.Id)).Take(5).ToList();
            var lights = selection.Where(p => rooms.HasLight(p.Record!)).Take(5).ToList();
            var decor = selection.Where(p => !pieces.HoldsStock(p.Id) && !rooms.HasLight(p.Record!)).ToArray();
            if (stock.Count == 0 || decor.Length == 0)
                throw new InvalidDataException($"Hall {index + 1}: no suitable furnishings.");
            var occupied = new List<HallGeometry.Placed>();
            var locations = new List<(int X, int Z)>();
            foreach (int z in new[] { -251, -193, -135, 119, 67, 16 })
            foreach (int x in new[] { -158, -101, -43, 16, 73, 130 })
            {
                if (x is >= -135 and <= -76 && z is >= -140 and <= 45) continue; // spiral and connecting stairs
                if (x is >= -43 and <= 35 && z >= 0) continue; // central approach
                locations.Add((x, z));
            }
            locations = [.. locations.OrderBy(p => p.Z >= 0 ? 1 : 0).ThenBy(p => random.Next())];
            int count = 0;
            foreach (var (x, z) in locations)
            {
                if (Vector2.Distance(new(x, z), new(receptionX, receptionZ)) < 55) continue;
                if (layout.Instances.Any(i => Vector2.Distance(new(x, z), new(i.Position.X, i.Position.Z)) < 26)) continue;
                var piece = count < stock.Count ? stock[count] : count % 5 == 0 && lights.Count > 0
                    ? lights[(count / 5 + variants) % lights.Count] : decor[(count + variants) % decor.Length];
                float yaw = z < 0 ? (variants % 2) * 90 : 180 - (variants % 2) * 90;
                var position = new Vector3(x, 4.64f, z);
                var fitted = new HallGeometry.Placed(position, yaw, piece.Box!.Value);
                if (occupied.Any(o => HallGeometry.Overlap(o, fitted, 8))) continue;
                var previous = original.FirstOrDefault(i => i.Target == piece.Id && !layout.Instances.Contains(i));
                Place(previous ?? new FcsInstance { Id = $"{data.NextId++}-GuildQuests-INGAME", Target = piece.Id }, x, z, yaw);
                occupied.Add(fitted);
                count++;
            }
            Console.WriteLine($"furnished hall {index + 1:00}: {count} pieces, {occupied.Count} measured, {layout.Instances.Select(i => i.Target).Distinct().Count()} record types");
            if (count < 16) throw new InvalidDataException($"Hall {index + 1}: only {count} pieces placed.");
            foreach (var item in original.Except(layout.Instances)) removed.UnionWith(item.States);

            void Place(FcsInstance item, float x, float z, float yaw = 0)
            {
                const float Floor = 4.64f;
                item.Position = new Vector3(x, Floor, z);
                item.Rotation = Fcs.Yaw(yaw);
                layout.Instances.Add(item);
                foreach (string key in item.States)
                    if (states.TryGetValue(key, out var state))
                    {
                        state.Ints["floornum"] = 0;
                        if (state.Floats.ContainsKey("world Y pos")) state.Floats["world Y pos"] = Floor;
                    }
            }
        }
        data.Records.RemoveAll(r => removed.Contains(r.StringId));
        FcsWriter.WriteFile(data, file);
    }

    static void SeatStaff(GameData generated, string directory)
    {
        var floor = new TrialFloors(generated);
        var walk = new HallWalk(generated);
        string file = Path.Combine(directory, "interiors.level");
        var data = FcsReader.ReadFile(file);
        foreach (var layout in data.Records.Where(r => r.Strings.TryGetValue("associated building", out string? id)
            && Array.IndexOf(Ids.SiteHouses, id) >= 0))
        {
            int site = Array.IndexOf(Ids.SiteHouses, layout.Strings["associated building"]);
            if (floor.MeshOf(site, out var problem) is not { } m) throw new InvalidDataException($"Hall {site + 1}: {problem}");
            var board = layout.Instances.Single(item => Ids.IsQuestBoard(item.Target));
            if (walk.Test(site).Cut.Any(problem => problem.StartsWith("quest board", StringComparison.Ordinal)))
            {
                var target = TrialFloorSpots.ToWorld(board.Position with { Z = board.Position.Z - 215 }, m.House, m.Yaw);
                var candidate = Enumerable.Range(0, m.Mesh.Kept.Length).Where(i => m.Mesh.Kept[i])
                    .Select(m.Mesh.Centre)
                    .Where(at => Math.Abs(at.Y - target.Y) < 8)
                    .OrderBy(at => Vector3.DistanceSquared(at, target))
                    .First(at => Enumerable.Range(0, 8).Count(k =>
                    {
                        float x = at.X + MathF.Cos(k * MathF.PI / 4) * 18;
                        float z = at.Z + MathF.Sin(k * MathF.PI / 4) * 18;
                        return m.Mesh.Nearest(x, at.Y, z, 5, out _) >= 0;
                    }) >= 7);
                board.Position = TrialFloorSpots.ToHouse(candidate, m.House, m.Yaw);
                var counter = layout.Instances.Single(item => generated.Db.Find(item.Target) is { } rec &&
                    rec.GetBool("is node") && rec.GetInt("node type") == 0);
                counter.Position = board.Position with { X = board.Position.X - 42 };
                Console.WriteLine($"Repositioned hall {site + 1:00}'s board and counter within its reachable floor.");
            }
            var targets = new List<Vector3>();
            foreach (var post in layout.Instances.Where(i => generated.Db.Find(i.Target)?.GetBool("is node") == true))
            {
                var wanted = TrialFloorSpots.ToWorld(post.Position, m.House, m.Yaw);
                var nearest = Enumerable.Range(0, m.Mesh.Kept.Length).Where(i => m.Mesh.Kept[i])
                    .Select(m.Mesh.Centre)
                    .Where(c => Math.Abs(c.Y - wanted.Y) < 9 &&
                        targets.All(t => Vector2.Distance(new(t.X, t.Z), new(c.X, c.Z)) >= 17))
                    .OrderBy(c => Vector3.DistanceSquared(c, wanted)).FirstOrDefault();
                if (nearest == default) throw new InvalidDataException($"Hall {site + 1}: no separated point for a staff post.");
                targets.Add(nearest);
                post.Position = TrialFloorSpots.ToHouse(nearest, m.House, m.Yaw);
            }
            if (targets.Count != 16) throw new InvalidDataException($"Hall {site + 1}: expected 16 usable staff positions, found {targets.Count}.");
        }
        FcsWriter.WriteFile(data, file);
    }

    static void RewriteZones(GameData world, GameData baseGame, string directory, Dictionary<int, PublishedSpots.Spot> positions)
    {
        var zones = Directory.GetFiles(directory, "zone.*.zone").ToDictionary(p => Path.GetFileName(p), p => LevelFile.ReadFile(p));
        var outside = new OutsidePlacement(baseGame);
        var membership = new Membership(baseGame);
        var offices = new Dictionary<int, (FcsInstance Office, List<FcsRecord> States)>();
        foreach (var zone in zones.Values)
        {
            foreach (var list in zone.Data.Records.Where(r => r.StringId == "0-buildinglist").ToArray())
            {
                foreach (var item in list.Instances.ToArray())
                {
                    int site = Sites.NumberOf(item.Id);
                    if (site >= 0)
                    {
                        var state = zone.Data.Records.Where(r => item.States.Contains(r.StringId)).ToList();
                        offices.Add(site, (item, state));
                        zone.Data.Records.RemoveAll(state.Contains);
                        zone.Trailer = (zone.Trailer ?? []).Where(i => i != 900001 + site).ToArray();
                        list.Instances.Remove(item);
                    }
                    else if (Ids.SiteBanners.Contains(item.Target) || item.Target == Ids.GuildSign) list.Instances.Remove(item);
                }
            }
        }
        var template = positions.OrderBy(p => p.Key).Select(p =>
        {
            var centre = membership.Named(SiteTable.Sites[p.Key].Town, p.Value.X, p.Value.Z)?.At ?? new Vector2((float)p.Value.X, (float)p.Value.Z);
            var items = outside.For(p.Key, HqRecord, p.Value.X, p.Value.Z, p.Value.Yaw, centre);
            return (Spot: p.Value, Items: items);
        }).First(p => p.Items.Count == 3 && p.Items.Count(i => i.Record == Ids.GuildSign) == 1);
        var templateOrigin = outside.OriginOf(template.Spot.X, template.Spot.Z);
        var inverse = Quaternion.Inverse(Fcs.Yaw(template.Spot.Yaw));
        foreach (var (index, spot) in positions.OrderBy(kv => kv.Key))
        {
            var zone = WorldLayout.ZoneOf(spot.X, spot.Z);
            world.World.ZoneInfo.TryGetValue(zone, out var info);
            if (!zones.TryGetValue(zone.FileName, out var level))
            {
                level = new LevelFile { Format = 15, Data = new FcsFile { FileType = FcsFileType.V15, NextId = info?.NextId ?? 1 }, Trailer = [] };
                zones.Add(zone.FileName, level);
            }
            var list = level.Data.Records.FirstOrDefault(r => r.StringId == "0-buildinglist");
            if (list is null)
            {
                list = Fcs.New(RecordTypes.INSTANCE_COLLECTION, "0-buildinglist", "0");
                level.Data.Records.Add(list);
            }
            var (office, states) = offices[index];
            office.Position = new Vector3((float)spot.X, 0, (float)spot.Z);
            office.Rotation = Fcs.Yaw(spot.Yaw);
            list.Instances.Add(office);
            foreach (var state in states)
            {
                var h = Hand.Read(state, "handle");
                (h with { C = zone.Y * 64 + zone.X + 1 }).Write(state, "handle");
                level.Data.Records.Add(state);
                level.Trailer = [..level.Trailer ?? [], h.I];
            }
            if (info is not null) level.Trailer = [..level.Trailer ?? [], ..info.Slots];
            var town = SiteTable.Sites[index];
            var centre = membership.Named(town.Town, spot.X, spot.Z)?.At ?? new Vector2((float)spot.X, (float)spot.Z);
            var dress = outside.For(index, HqRecord, spot.X, spot.Z, spot.Yaw, centre);
            if (dress.Count != 3 || dress[0].How.Contains("roof", StringComparison.OrdinalIgnoreCase))
            {
                var targetOrigin = outside.OriginOf(spot.X, spot.Z);
                var rotation = Fcs.Yaw(spot.Yaw);
                dress = template.Items.Select(item => new OutsidePlacement.Thing(
                    item.Record == Ids.GuildSign ? Ids.GuildSign : Ids.SiteBanners[index],
                    targetOrigin + Vector3.Transform(Vector3.Transform(item.At - templateOrigin, inverse), rotation),
                    item.Yaw - template.Spot.Yaw + spot.Yaw,
                    "standard HQ wall anchors")).ToList();
            }
            int banner = 0;
            foreach (var piece in dress)
            {
                int k = piece.Record == Ids.GuildSign ? 0 : ++banner;
                list.Instances.Add(new FcsInstance
                {
                    Id = Sites.OutsideInstanceOf(index, k), Target = piece.Record,
                    Position = piece.At with { Y = outside.InstanceY(piece.At) }, Rotation = Fcs.Yaw(piece.Yaw),
                });
            }
            if (dress.Count != 3 || banner != 2)
                throw new InvalidDataException($"{town.Town}: expected a sign and two guild flags, found {dress.Count - banner} signs and {banner} flags.");
            Console.WriteLine($"HQ {index + 1:00} {town.Town}: 1 sign and 2 flags ({dress[0].How})");
        }
        if (RpgClassesCompat.Locate(world.Install) is { } rpg)
        {
            var plan = RpgClassesCompat.Read(rpg, baseGame);
            var targets = plan.Houses.Select(h => h.Target).ToHashSet(StringComparer.Ordinal);
            foreach (var b in world.World.Buildings().Where(b =>
                 b.InstanceId.EndsWith("-KenshiRPGClasses-INGAME", StringComparison.Ordinal) && targets.Contains(b.BuildingId)))
            {
                if (!zones.TryGetValue(b.Zone.FileName, out var level))
                {
                    world.World.ZoneInfo.TryGetValue(b.Zone, out var info);
                    level = new LevelFile { Format = 15, Data = new FcsFile
                    {
                        FileType = FcsFileType.V15, NextId = info?.NextId ?? 1,
                    }, Trailer = info?.Slots.ToArray() ?? [] };
                    zones.Add(b.Zone.FileName, level);
                }
                var list = level.Data.Records.FirstOrDefault(r => r.StringId == "0-buildinglist");
                if (list is null) { list = Fcs.New(RecordTypes.INSTANCE_COLLECTION, "0-buildinglist", "0"); level.Data.Records.Add(list); }
                if (list.Instances.Any(i => i.Id == b.InstanceId)) continue;
                list.Instances.Add(new FcsInstance { Id = b.InstanceId, Position = b.Position });
                Console.WriteLine($"Cleared relocated RPG Classes guild {b.InstanceId} in {b.Zone}");
            }
        }
        foreach (var (name, level) in zones)
        {
            level.Trailer = (level.Trailer ?? []).Distinct().Order().ToArray();
            using var stream = File.Create(Path.Combine(directory, name!));
            level.Write(stream);
        }
    }
}
