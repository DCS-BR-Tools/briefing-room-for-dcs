// ESCORT MISSION OBJECTIVES
// Escort a group of units from A to B with potential threats along the way

using System;
using System.Collections.Generic;
using System.Linq;
using BriefingRoom4DCS.Data;
using BriefingRoom4DCS.Generator.UnitMaker;
using BriefingRoom4DCS.Mission;
using BriefingRoom4DCS.Template;

namespace BriefingRoom4DCS.Generator.Mission.Objectives
{
    internal class Escort
    {
        internal static List<Waypoint> CreateObjective(
            IBriefingRoom briefingRoom,
            MissionTemplateSubTaskRecord task,
            DBEntryObjectiveTask taskDB,
            DBEntryObjectiveTarget targetDB,
            DBEntryObjectiveTargetBehavior targetBehaviorDB,
            ref int objectiveIndex,
            ref Coordinates objectiveCoordinates,
            ObjectiveOption[] objectiveOptions,
            ref DCSMission mission,
            string[] featuresID,
            List<UnitFamily> preSelectedUnitFamilies)
        {
            var ctx = new ObjectiveContext
            {
                BriefingRoom = briefingRoom,
                Task = task,
                TaskDB = taskDB,
                TargetDB = targetDB,
                TargetBehaviorDB = targetBehaviorDB,
                ObjectiveOptions = objectiveOptions,
                Mission = mission,
                FeaturesID = featuresID,
                ObjectiveIndex = objectiveIndex,
                ObjectiveCoordinates = objectiveCoordinates
            };
            ctx.InitializeUnitData(preSelectedUnitFamilies);

            // Get units with validation
            ObjectiveCreationHelpers.GetUnitsWithValidation(ctx);

            var presetDB = ctx.Task.HasPreset ? briefingRoom.Database.GetEntry<DBEntryObjectivePreset>(ctx.Task.Preset) : null;
            if (presetDB != null && presetDB.DynamicEscortBehavior && ctx.UnitDBs.FirstOrDefault() is DBEntryAircraft aircraftDB)
            {
                string newBehaviorId = ResolveDynamicEscortBehaviorId(targetBehaviorDB.Location, aircraftDB, targetBehaviorDB.Destination);
                if (newBehaviorId != null)
                {
                    targetBehaviorDB = briefingRoom.Database.GetEntry<DBEntryObjectiveTargetBehavior>(newBehaviorId);
                    ctx.TargetBehaviorDB = targetBehaviorDB;
                    if (newBehaviorId.StartsWith("Attack"))
                        ctx.ExtraSettings["DCSTask"] = ResolveGroundAttackTask(aircraftDB, ctx.Mission.TemplateRecord.ContextDecade);

                    int dynamicBehaviorIndex = ObjectiveUtils.GetTemplateObjectiveIndex(ctx.Mission.TemplateRecord?.Objectives, ctx.Task);
                    if (dynamicBehaviorIndex < 0)
                        dynamicBehaviorIndex = ctx.ObjectiveIndex;
                    ctx.Mission.SetValue(ObjectiveUtils.DynamicBehaviorKey(dynamicBehaviorIndex), newBehaviorId);
                }
            }
            // Get transport origin and destination for escort
            var (originAirbase, unitCoordinates) = targetBehaviorDB.Location == DBEntryObjectiveTargetBehaviorLocation.PlayerAirbase && targetDB.UnitCategory.IsAircraft()
                ? (ctx.Mission.PlayerAirbase, ctx.Mission.PlayerAirbase.Coordinates)
                : ObjectiveTransportUtils.GetTransportOrigin(briefingRoom, ref ctx.Mission, targetBehaviorDB.Location, objectiveCoordinates, true, ctx.ObjectiveTargetUnitFamily.GetUnitCategory());
            if (IsRampSpawnLocation(targetBehaviorDB.Location) && targetDB.UnitCategory.IsAircraft())
                unitCoordinates = ObjectiveUtils.PlaceInAirbase(briefingRoom, ref ctx.Mission, ctx.ExtraSettings, targetBehaviorDB, unitCoordinates, ctx.UnitCount, ctx.UnitDBs.First(), true);
            
            var (airbase, destinationPoint) = ObjectiveTransportUtils.GetTransportDestination(briefingRoom, ref ctx.Mission, targetBehaviorDB.Location, targetBehaviorDB.Destination, unitCoordinates, objectiveCoordinates, task.TransportDistance, originAirbase?.DCSID ?? -1, true, ctx.ObjectiveTargetUnitFamily.GetUnitCategory(), targetBehaviorDB.ID.StartsWith("ToFrontLine"));
            if (airbase == null && targetDB.UnitCategory == UnitCategory.Plane && targetBehaviorDB.ID.StartsWith("Insert"))
                (airbase, destinationPoint) = ResolveFixedWingInsertionDestination(briefingRoom, ref ctx.Mission, ctx, targetBehaviorDB.Location, originAirbase, unitCoordinates, objectiveCoordinates, destinationPoint);
            if (airbase != null)
                ctx.ExtraSettings.Add("EndAirbaseId", airbase.DCSID);
            ctx.ObjectiveCoordinates = destinationPoint;
            ctx.UnitCoordinates = unitCoordinates;

            ctx.ExtraSettings.Add("playerCanDrive", false);
            ctx.ExtraSettings["GroupX2"] = ctx.ObjectiveCoordinates.X;
            ctx.ExtraSettings["GroupY2"] = ctx.ObjectiveCoordinates.Y;
            ctx.GroupFlags |= GroupFlags.RadioAircraftSpawn;

            ObjectiveCreationHelpers.AddAircraftSpawnFlags(ctx);

            var escortedAircraftDB = ctx.UnitDBs.FirstOrDefault() as DBEntryAircraft;
            var taskType = ctx.ObjectiveTargetUnitFamily switch
            {
                UnitFamily.PlaneAttack or UnitFamily.PlaneBomber or UnitFamily.PlaneStrike => DCSTask.GroundAttack,
                UnitFamily.PlaneSEAD => DCSTask.SEAD,
                UnitFamily.HelicopterAttack => DCSTask.CAS,
                UnitFamily.PlaneTransport or UnitFamily.HelicopterTransport or UnitFamily.HelicopterUtility => DCSTask.Transport,
                UnitFamily.PlaneAWACS => DCSTask.AWACS,
                UnitFamily.PlaneTankerBasket or UnitFamily.PlaneTankerBoom => DCSTask.Refueling,
                UnitFamily.PlaneDrone => DCSTask.Reconnaissance,
                UnitFamily.PlaneFighter or UnitFamily.PlaneInterceptor when targetBehaviorDB.ID.StartsWith("Attack") => ResolveGroundAttackTask(escortedAircraftDB, ctx.Mission.TemplateRecord.ContextDecade),
                UnitFamily.PlaneFighter or UnitFamily.PlaneInterceptor when targetBehaviorDB.ID.StartsWith("Recon") => DCSTask.Reconnaissance,
                UnitFamily.PlaneFighter or UnitFamily.PlaneInterceptor when targetBehaviorDB.ID.StartsWith("Insert") => DCSTask.Transport,
                UnitFamily.PlaneFighter or UnitFamily.PlaneInterceptor => DCSTask.CAP,
                _ when targetBehaviorDB.ID.StartsWith("Attack") => ResolveGroundAttackTask(escortedAircraftDB, ctx.Mission.TemplateRecord.ContextDecade),
                _ when targetBehaviorDB.ID.StartsWith("Recon") => DCSTask.Reconnaissance,
                _ when targetBehaviorDB.ID.StartsWith("Insert") => DCSTask.Transport,
                _ => DCSTask.Nothing
            };
            ctx.ExtraSettings.AddIfKeyUnused("DCSTask", taskType);

            var groupLua = targetBehaviorDB.GroupLua[(int)targetDB.DCSUnitCategory];
            if (originAirbase != null)
                ctx.ExtraSettings["HotStart"] = true;
            
            if (airbase != null && ctx.ObjectiveTargetUnitFamily.GetUnitCategory().IsAircraft())
            {
                groupLua = "AircraftLanding";
                if (ctx.Mission.AirbaseDB.Find(x => x.DCSID == airbase.DCSID).Coalition == GeneratorTools.GetSpawnPointCoalition(ctx.Mission.TemplateRecord, Side.Enemy, true))
                    groupLua = ObjectiveCreationHelpers.GetAttackingAircraftGroupLua(ctx.ObjectiveTargetUnitFamily, groupLua);
            }
            else if (ctx.ObjectiveTargetUnitFamily == UnitFamily.HelicopterTransport ||
                     ctx.ObjectiveTargetUnitFamily == UnitFamily.HelicopterUtility ||
                     (targetDB.UnitCategory == UnitCategory.Helicopter && targetBehaviorDB.ID.StartsWith("Insert")))
            {
                groupLua = "HeloCombatDrop";
            }
            else if (airbase == null && groupLua == "AircraftLanding")
            {
                groupLua = "AircraftMoving";
            }

            if (ctx.UnitDBs.FirstOrDefault() is DBEntryAircraft escortedAircraft)
                ctx.ExtraSettings["Speed"] = GetEscortSpeed(briefingRoom.Database, escortedAircraft, ctx.Mission.TemplateRecord.PlayerFlightGroups);

            GroupInfo? VIPGroupInfo = UnitGenerator.AddUnitGroup(
                briefingRoom,
                ref ctx.Mission,
                ctx.Units,
                taskDB.TargetSide,
                ctx.ObjectiveTargetUnitFamily,
                groupLua, ctx.LuaUnit,
                unitCoordinates,
                ctx.GroupFlags,
                ctx.ExtraSettings);

            if (!VIPGroupInfo.HasValue)
                throw new BriefingRoomException(briefingRoom.Database, mission.LangKey, "FailedToGenerateGroupObjective");

            // Capture the clean callsign/group name now, before AssignTargetSuffix() below appends
            // the "-TGT-<objective>" scripting suffix onto DCSGroup.Name.
            var escortGroupName = VIPGroupInfo.Value.Name;

            VIPGroupInfo.Value.DCSGroups.ForEach(grp =>
            {
                grp.LateActivation = true;
                grp.Visible = task.ProgressionActivation ? task.ProgressionOptions.Contains(ObjectiveProgressionOption.PreProgressionSpottable) : true;
            });

            ObjectiveCreationHelpers.AddUnlimitedFuelTask(ctx, VIPGroupInfo.Value);

            // Setup Threats based on unit category
            var playerHasPlanes = ctx.Mission.TemplateRecord.PlayerFlightGroups.Any(x => briefingRoom.Database.GetEntry<DBEntryJSONUnit>(x.Aircraft).Category == UnitCategory.Plane) || ctx.Mission.TemplateRecord.AirbaseDynamicSpawn != DsAirbase.None;
            CreateThreats(briefingRoom, ref ctx.Mission, unitCoordinates, ctx.ObjectiveCoordinates, VIPGroupInfo, targetDB.UnitCategory, playerHasPlanes);

            ctx.ObjectiveName = ctx.Mission.WaypointNameGenerator.GetWaypointName();
            if (targetBehaviorDB.ID.EndsWith("OnRoads") && targetDB.UnitCategory.IsGroundMoving())
                briefingRoom.PrintTranslatableWarning("EscortOnRoadsImperfect", ctx.ObjectiveName);

            // Add pickup waypoint
            var cargoWaypoint = ObjectiveCreationHelpers.GenerateObjectiveWaypoint(briefingRoom.Database, ref ctx.Mission, task, unitCoordinates, unitCoordinates, $"{ctx.ObjectiveName} Pickup", scriptIgnore: true);
            ctx.Mission.Waypoints.Add(cargoWaypoint);
            ctx.ObjectiveWaypoints.Add(cargoWaypoint);

            ObjectiveUtils.AssignTargetSuffix(ref VIPGroupInfo, ctx.ObjectiveName, false);
            bool isRampSpawn = originAirbase != null && IsRampSpawnLocation(ctx.TargetBehaviorDB.Location);
            AddEscortBriefingTokens(ctx, VIPGroupInfo.Value, targetDB.UnitCategory, escortGroupName, isRampSpawn);
            AddEscortKneeboardFlightEntry(ctx, VIPGroupInfo.Value, targetDB.UnitCategory, escortGroupName, originAirbase, isRampSpawn);
            ObjectiveCreationHelpers.AddBriefingItems(ctx, VIPGroupInfo.Value, false);            
            ObjectiveCreationHelpers.AddBriefingRemarks(ctx, ObjectiveCreationHelpers.GetPluralIndex(VIPGroupInfo.Value, false));
            ObjectiveCreationHelpers.AddOggFilesAndFeatures(ctx, VIPGroupInfo.Value);

            ctx.Mission.ObjectiveCoordinates.Add(ctx.ObjectiveCoordinates);
            
            // Add escort end trigger zone
            var zoneId = ZoneMaker.AddZone(ref ctx.Mission, $"Escort End Zone {ctx.ObjectiveName}", ctx.ObjectiveCoordinates, VIPGroupInfo.Value.UnitDB.IsAircraft ? briefingRoom.Database.Common.DropOffDistanceMeters * 10 : briefingRoom.Database.Common.DropOffDistanceMeters);
            TriggerMaker.AddEscortEndTrigger(ref ctx.Mission, zoneId, VIPGroupInfo.Value.GroupID, objectiveIndex);

            // Update ref parameters
            mission = ctx.Mission;
            objectiveCoordinates = ctx.ObjectiveCoordinates;

            return ObjectiveCreationHelpers.FinalizeObjective(ctx, VIPGroupInfo.Value);
        }

        /// <summary>
        /// Caps the escorted aircraft's cruise speed to the slowest player flight of the same unit category
        /// so mixed plane/helicopter flights do not slow fixed-wing escorts down to helicopter speeds.
        /// </summary>
        internal static double GetEscortSpeed(IDatabase database, DBEntryAircraft escortedAircraft, IEnumerable<MissionTemplateFlightGroupRecord> playerGroups) =>
            playerGroups
                .Select(g => database.GetEntry<DBEntryJSONUnit>(g.Aircraft) as DBEntryAircraft)
                .Where(a => a != null && a.Category == escortedAircraft.Category && a.CruiseSpeed > 0)
                .Select(a => a.CruiseSpeed)
                .Append(escortedAircraft.CruiseSpeed)
                .Min();

        /// <summary>
        /// Exposes the escorted unit's callsign/group name and cruise altitude to the briefing/kneeboard
        /// task text via the $ESCORTGROUPNAME$ and $ESCORTALTITUDECLAUSE$ tokens (see
        /// Database/ObjectiveTasks/Escort.ini). Altitude is left blank for non-aircraft targets
        /// (ground/ship escorts have no meaningful "altitude").
        /// </summary>
        private static void AddEscortBriefingTokens(ObjectiveContext ctx, GroupInfo escortedGroup, UnitCategory unitCategory, string groupName, bool isRampSpawn)
        {
            ctx.LuaExtraSettings["EscortGroupName"] = groupName;

            string altitudeClause = "";
            if (!isRampSpawn &&
                (unitCategory == UnitCategory.Plane || unitCategory == UnitCategory.Helicopter) &&
                escortedGroup.UnitDB is DBEntryAircraft aircraftDB)
            {
                int altitudeFt = (int)Math.Round(aircraftDB.CruiseAlt * Toolbox.METERS_TO_FEET / 500.0) * 500;
                bool isHelicopter = aircraftDB.Families != null && aircraftDB.Families.Length > 0 && aircraftDB.Families[0].GetUnitCategory() == UnitCategory.Helicopter;
                string altTypeStr = ctx.BriefingRoom.Database.Language.Translate(ctx.Mission.LangKey, isHelicopter ? "EscortAltitudeAGL" : "EscortAltitudeMSL");
                altitudeClause = " " + ctx.BriefingRoom.Database.Language.Translate(ctx.Mission.LangKey, "EscortAltitudeClause", altitudeFt.ToString("N0"), altTypeStr);
            }

            ctx.LuaExtraSettings["EscortAltitudeClause"] = altitudeClause;
        }

        /// <summary>
        /// Adds the escorted flight to the kneeboard "Flights" table and the full-briefing flight-groups
        /// table (Include/Html/KneeboardFlights.html, Briefing.html) so players can see its callsign,
        /// aircraft type, and radio frequency alongside their own flights. Only added for airborne
        /// escorts (Plane/Helicopter) - ground/ship escorts have no equivalent kneeboard table.
        /// </summary>
        private static void AddEscortKneeboardFlightEntry(ObjectiveContext ctx, GroupInfo escortedGroup, UnitCategory unitCategory, string groupName, DBEntryAirbase originAirbase, bool isRampSpawn)
        {
            if (unitCategory != UnitCategory.Plane && unitCategory != UnitCategory.Helicopter)
                return;

            var lang = ctx.BriefingRoom.Database.Language;
            string departure = isRampSpawn
                ? lang.Translate(ctx.Mission.LangKey, "EscortDepartureRamp", originAirbase.UIDisplayName.Get(ctx.Mission.LangKey))
                : lang.Translate(ctx.Mission.LangKey, "EscortDepartureAirSpawn");

            if (!isRampSpawn && escortedGroup.UnitDB is DBEntryAircraft aircraftDB)
            {
                double speed = ctx.ExtraSettings.ContainsKey("Speed") ? Convert.ToDouble(ctx.ExtraSettings["Speed"]) : aircraftDB.CruiseSpeed;
                int speedKts = (int)Math.Round(speed * Toolbox.METERS_PER_SECOND_TO_KNOTS);
                departure = lang.Translate(ctx.Mission.LangKey, "EscortDepartureWithSpeed", departure, speedKts.ToString("N0"));
            }

            ctx.Mission.Briefing.AddItem(DCSMissionBriefingItemType.FlightGroup,
                $"{groupName}{lang.Translate(ctx.Mission.LangKey, "EscortFlightTag")}\t" +
                $"{ctx.UnitCount}× {escortedGroup.UnitDB.UIDisplayName.Get(ctx.Mission.LangKey)}\t" +
                $"{GeneratorTools.FormatRadioFrequency(escortedGroup.Frequency)}\t" +
                "-\t" +
                $"{departure}\t" +
                $"{ctx.ObjectiveName}");
        }

        private static void CreateThreats(IBriefingRoom briefingRoom, ref DCSMission mission, Coordinates unitCoordinates, Coordinates objectiveCoordinates, GroupInfo? VIPGroupInfo, UnitCategory unitCategory, bool playerHasPlanes)
        {
            switch (unitCategory)
            {
                case UnitCategory.Plane:
                case UnitCategory.Helicopter:
                    CreateThreat(briefingRoom, ref mission, unitCoordinates, objectiveCoordinates, VIPGroupInfo, "CAP");
                    break;
                case UnitCategory.Ship:
                    if (playerHasPlanes && Toolbox.RollChance(AmountNR.High)) CreateThreat(briefingRoom, ref mission, unitCoordinates, objectiveCoordinates, VIPGroupInfo, "CAS");
                    if (Toolbox.RollChance(AmountNR.Average)) CreateThreat(briefingRoom, ref mission, unitCoordinates, objectiveCoordinates, VIPGroupInfo, "Helo");
                    if (Toolbox.RollChance(AmountNR.Low)) CreateThreat(briefingRoom, ref mission, unitCoordinates, objectiveCoordinates, VIPGroupInfo, "Ship");
                    break;
                default:
                    if (playerHasPlanes && Toolbox.RollChance(AmountNR.High)) CreateThreat(briefingRoom, ref mission, unitCoordinates, objectiveCoordinates, VIPGroupInfo, "CAS");
                    if (Toolbox.RollChance(AmountNR.Average)) CreateThreat(briefingRoom, ref mission, unitCoordinates, objectiveCoordinates, VIPGroupInfo, "Helo");
                    if (Toolbox.RollChance(AmountNR.VeryHigh)) CreateThreat(briefingRoom, ref mission, unitCoordinates, objectiveCoordinates, VIPGroupInfo, "Ground");
                    break;
            }
        }

        private static void CreateThreat(IBriefingRoom briefingRoom, ref DCSMission mission, Coordinates unitCoordinates, Coordinates objectiveCoordinates, GroupInfo? VIPGroupInfo, string type)
        {
            var (threatMinMax, threatUnitFamilies, groupLua, unitLua, unitCount, validSpawns, spawnDistance) = GetThreatValues(type);
            var threatExtraSettings = new Dictionary<string, object>
            {
                { "ObjectiveGroupID", VIPGroupInfo.Value.GroupID }
            };
            var zoneCoords = Coordinates.Lerp(unitCoordinates, objectiveCoordinates, threatMinMax.GetValue());
            threatExtraSettings["GroupX2"] = zoneCoords.X;
            threatExtraSettings["GroupY2"] = zoneCoords.Y;
            var groupFlags = GroupFlags.RadioAircraftSpawn;
            var (threatUnits, threatUnitDBs) = UnitGenerator.GetUnits(briefingRoom, ref mission, threatUnitFamilies, unitCount.GetValue(), Side.Enemy, groupFlags, ref threatExtraSettings, false);
            var spawnPoint = SpawnPointSelector.GetRandomSpawnPoint(briefingRoom.Database, ref mission, validSpawns, zoneCoords, spawnDistance, coalition: GeneratorTools.GetSpawnPointCoalition(mission.TemplateRecord, Side.Enemy));
            if (!spawnPoint.HasValue || threatUnits.Count == 0 || threatUnitDBs.Count == 0)
            {
                BriefingRoom.PrintToLog($"Failed to create threat for escort mission objective at {zoneCoords}. No valid spawn point or units found.");
                return;
            }
            GroupInfo? threatGroupInfo = UnitGenerator.AddUnitGroup(
                briefingRoom,
                ref mission,
                threatUnits,
                Side.Enemy,
                threatUnitDBs.First().Families.First(),
                groupLua, unitLua,
                spawnPoint.Value,
                GroupFlags.RadioAircraftSpawn,
                threatExtraSettings);
            var zoneId = ZoneMaker.AddZone(ref mission, $"Threat Trig {threatGroupInfo.Value.Name} attacking {VIPGroupInfo.Value.Name}", zoneCoords, VIPGroupInfo.Value.UnitDB.Category.IsAircraft() ? 3000 : 1524);
            TriggerMaker.AddEscortThreatTrigger(ref mission, zoneId, VIPGroupInfo.Value.GroupID, threatGroupInfo.Value.GroupID);
        }

        private static (MinMaxD, List<UnitFamily>, string, string, MinMaxI, SpawnPointType[], MinMaxD) GetThreatValues(string type) =>
            type switch
            {
                "CAP" => (new MinMaxD(0.1, 0.9), new List<UnitFamily> { UnitFamily.PlaneFighter, UnitFamily.PlaneInterceptor }, "AircraftCAPAttacking", "Aircraft", new MinMaxI(1, 4), new[] { SpawnPointType.Air }, new MinMaxD(20, 60)),
                "CAS" => (new MinMaxD(0.15, 0.8), new List<UnitFamily> { UnitFamily.PlaneAttack, UnitFamily.PlaneStrike }, "AircraftCASAttacking", "Aircraft", new MinMaxI(1, 4), new[] { SpawnPointType.Air }, new MinMaxD(10, 40)),
                "Helo" => (new MinMaxD(0.02, 0.7), new List<UnitFamily> { UnitFamily.HelicopterAttack }, "AircraftCASAttacking", "Aircraft", new MinMaxI(1, 4), new[] { SpawnPointType.Air }, new MinMaxD(10, 20)),
                "Ship" => (new MinMaxD(0.05, 0.6), new List<UnitFamily> { UnitFamily.ShipCruiser, UnitFamily.ShipFrigate, UnitFamily.ShipSpeedboat, UnitFamily.ShipSubmarine }, "ShipAttacking", "Ship", new MinMaxI(1, 4), new[] { SpawnPointType.Sea }, new MinMaxD(30, 60)),
                _ => (new MinMaxD(0.05, 0.7), new List<UnitFamily> { UnitFamily.VehicleAPC, UnitFamily.VehicleMBT, UnitFamily.Infantry }, "VehicleAttackingUncontrolled", "Vehicle", new MinMaxI(1, 10), new[] { SpawnPointType.LandMedium, SpawnPointType.LandLarge }, new MinMaxD(5, 20))
            };

        /// <summary>
        /// Returns true when the escort origin behavior spawns aircraft on an airbase ramp (including the player airbase).
        /// </summary>
        internal static bool IsRampSpawnLocation(DBEntryObjectiveTargetBehaviorLocation location) =>
            Constants.AIRBASE_LOCATIONS.Contains(location) || location == DBEntryObjectiveTargetBehaviorLocation.PlayerAirbase;

        /// <summary>
        /// Resolves a task-specific escort target behavior ID while preserving the original origin location type.
        /// Returns null when the behavior already specifies an explicit non-default destination (such as an airbase).
        /// </summary>
        internal static string ResolveDynamicEscortBehaviorId(
            DBEntryObjectiveTargetBehaviorLocation location,
            DBEntryAircraft aircraftDB,
            DBEntryObjectiveTargetBehaviorLocation destination = DBEntryObjectiveTargetBehaviorLocation.Default)
        {
            if (destination != DBEntryObjectiveTargetBehaviorLocation.Default)
                return null;

            string behaviorPrefix = null;
            if (aircraftDB.Tasks.Contains(DCSTask.GroundAttack) || aircraftDB.Tasks.Contains(DCSTask.CAS))
                behaviorPrefix = "AttackObjective";
            else if (aircraftDB.Tasks.Contains(DCSTask.Reconnaissance))
                behaviorPrefix = "ReconObjective";
            else if (aircraftDB.Tasks.Contains(DCSTask.Transport))
                behaviorPrefix = "InsertAtObjective";

            if (behaviorPrefix == null)
                return null;

            string behaviorSuffix = location switch
            {
                DBEntryObjectiveTargetBehaviorLocation.PlayerAirbase => "",
                var loc when Constants.AIRBASE_LOCATIONS.Contains(loc) => "FromAirbase",
                _ => "FromAir"
            };

            return $"{behaviorPrefix}{behaviorSuffix}";
        }

        /// <summary>
        /// Selects a ground-attack <see cref="DCSTask"/> supported by <paramref name="aircraftDB"/> (preferring tasks
        /// with available payloads for <paramref name="decade"/>) so multirole fighters receive air-to-ground ordnance.
        /// </summary>
        internal static DCSTask ResolveGroundAttackTask(DBEntryAircraft aircraftDB, Decade decade)
        {
            if (aircraftDB == null)
                return DCSTask.GroundAttack;

            bool isHelicopter = aircraftDB.Families != null &&
                                aircraftDB.Families.Length > 0 &&
                                aircraftDB.Families[0].GetUnitCategory() == UnitCategory.Helicopter;
            DCSTask[] candidates = isHelicopter
                ? [DCSTask.CAS, DCSTask.GroundAttack]
                : [DCSTask.GroundAttack, DCSTask.CAS];

            if (aircraftDB.Payloads != null && aircraftDB.Payloads.Count > 0)
            {
                foreach (var candidate in candidates)
                {
                    if (aircraftDB.Payloads.Any(p => p.tasks != null && p.tasks.Contains((int)candidate) && (int)p.decade <= (int)decade))
                        return candidate;
                }
                foreach (var candidate in candidates)
                {
                    if (aircraftDB.Payloads.Any(p => p.tasks != null && p.tasks.Contains((int)candidate)))
                        return candidate;
                }
            }

            if (aircraftDB.Tasks != null)
            {
                foreach (var candidate in candidates)
                {
                    if (aircraftDB.Tasks.Contains(candidate))
                        return candidate;
                }
            }

            return isHelicopter ? DCSTask.CAS : DCSTask.GroundAttack;
        }

        /// <summary>
        /// Resolves a suitable friendly destination airfield for fixed-wing insertion behaviors (which have
        /// <c>Destination=Default</c> in INI) so <c>AircraftLanding</c> receives valid airfield coordinates and <c>EndAirbaseId</c>.
        /// </summary>
        private static (DBEntryAirbase airbase, Coordinates destinationPoint) ResolveFixedWingInsertionDestination(
            IBriefingRoom briefingRoom,
            ref DCSMission mission,
            ObjectiveContext ctx,
            DBEntryObjectiveTargetBehaviorLocation originLocation,
            DBEntryAirbase originAirbase,
            Coordinates unitCoordinates,
            Coordinates objectiveCoordinates,
            Coordinates fallbackCoordinates)
        {
            var friendlyCoalition = GeneratorTools.GetSpawnPointCoalition(mission.TemplateRecord, Side.Ally, forceSide: true);
            var rampOriginIds = new HashSet<int>();
            if (originLocation == DBEntryObjectiveTargetBehaviorLocation.PlayerAirbase && originAirbase != null)
                rampOriginIds.Add(originAirbase.DCSID);
            if (ctx.ExtraSettings.TryGetValue("GroupAirbaseID", out var groupAirbaseObj) && groupAirbaseObj is int groupAirbaseId)
                rampOriginIds.Add(groupAirbaseId);

            var preferredExcludeIds = new HashSet<int>(rampOriginIds);
            if (originAirbase != null)
                preferredExcludeIds.Add(originAirbase.DCSID);

            if (ctx.UnitDBs.FirstOrDefault() is DBEntryAircraft insertionAircraftDB)
            {
                try
                {
                    var (selectedAirbase, _, parkingCoords) = SpawnPointSelector.GetAirbaseAndParking(
                        briefingRoom,
                        mission,
                        objectiveCoordinates,
                        ctx.UnitCount,
                        friendlyCoalition,
                        insertionAircraftDB,
                        preferredExcludeIds.ToArray());
                    if (friendlyCoalition.HasValue)
                        mission.PopulatedAirbaseIds[friendlyCoalition.Value].Add(selectedAirbase.DCSID);
                    var destCoords = parkingCoords.Count > 0 ? Toolbox.RandomFrom(parkingCoords) : selectedAirbase.Coordinates;
                    return (selectedAirbase, destCoords);
                }
                catch (BriefingRoomException)
                {
                    // Fall through to compatible friendly runway fallback when parking demand cannot be satisfied.
                }
            }

            double minAirSpawnSeparationMeters = briefingRoom.Database.Common.DropOffDistanceMeters * 10;
            var fallbackAirbase = mission.AirbaseDB
                .Where(a => !rampOriginIds.Contains(a.DCSID) &&
                            (friendlyCoalition == null || friendlyCoalition == Coalition.Neutral || a.Coalition == friendlyCoalition) &&
                            (a.RunwayLengthFt > 0 || a.ParkingSpots.Any(p => p.ParkingType != ParkingSpotType.HelicopterOnly && p.ParkingType != ParkingSpotType.Unknown)) &&
                            (rampOriginIds.Count > 0 || unitCoordinates.GetDistanceFrom(a.Coordinates) > minAirSpawnSeparationMeters))
                .OrderBy(a => preferredExcludeIds.Contains(a.DCSID) ? 1 : 0)
                .ThenBy(a => objectiveCoordinates.GetDistanceFrom(a.Coordinates))
                .FirstOrDefault();

            if (fallbackAirbase != null)
            {
                if (friendlyCoalition.HasValue)
                    mission.PopulatedAirbaseIds[friendlyCoalition.Value].Add(fallbackAirbase.DCSID);
                return (fallbackAirbase, fallbackAirbase.Coordinates);
            }

            return (null, fallbackCoordinates);
        }
    }
}