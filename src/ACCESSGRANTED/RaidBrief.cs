using System;
using System.Collections.Generic;
using EFT;
using EFT.Quests;
using SPTushonka.Reflection.Il2Cpp;

namespace ACCESSGRANTED
{
    /// <summary>
    /// The raid that is loading, as far as the terminal's words go: the map, the time of day, the
    /// season, the tasks to do there and, once the game has it, the weather. Read once from what
    /// the player already picked; nothing is asked of the server. The map and the tasks are only
    /// named with Show Map Name on: off, it says no more than that there is work to do there.
    /// </summary>
    internal static class RaidBrief
    {
        private enum Light
        {
            Unknown,
            Night,
            Dawn,
            Day,
            Dusk
        }

        /// <summary>The game's map ids, as the terminal's own lines name them (see Lore).</summary>
        private static readonly Dictionary<string, string> MapNames = new Dictionary<string, string>
        {
            { "bigmap", "CUSTOMS" },
            { "factory4", "FACTORY" },
            { "woods", "WOODS" },
            { "shoreline", "SHORELINE" },
            { "interchange", "INTERCHANGE" },
            { "rezervbase", "RESERVE" },
            { "lighthouse", "LIGHTHOUSE" },
            { "tarkovstreets", "STREETS" },
            { "laboratory", "THE LAB" },
            { "laboratory_dark", "THE LAB" },
            { "sandbox", "GROUND ZERO" }
        };

        /// <summary>Maps with no sky over the player: no season, no weather.</summary>
        private static readonly HashSet<string> Indoors = new HashSet<string> { "factory4", "laboratory", "laboratory_dark", "labyrinth" };

        /// <summary>Maps whose clock is not the one the map screen shows.</summary>
        private static readonly HashSet<string> NoClock = new HashSet<string> { "factory4", "laboratory", "laboratory_dark", "labyrinth", "terminal", "icebreaker" };

        /// <summary>Versions of one place under more than one id: a task for one can be done in any.</summary>
        private static readonly string[][] SamePlace =
        {
            new[] { "55f2d3fd4bdc2d5f408b4567", "59fc81d786f774390775787e" },
            new[] { "653e6760052c01c1c805532f", "65b8d6f5cdde2479cb2a3125", "68236e8153654e8c1200798a" },
            new[] { "5b0fc42d86f7744a585f9105", "6a294a5b5eb5f9a1700417b7" }
        };

        private static bool _known;
        private static string _map;
        private static string _name;
        private static bool _indoors;
        private static Light _light;
        private static string _clock;
        private static string _season;
        private static string _weather;
        private static readonly List<string> Tasks = new List<string>();
        private static int _taskCount;

        /// <summary>A real raid is loading and what it is has been read.</summary>
        internal static bool Live =>
            _known && StartupTracker.Active && !StartupTracker.Preview && StartupTracker.Kind == RunKind.Deploy;

        /// <summary>The map this raid is on, as Lore names it; null unless it may be named and Lore knows it.</summary>
        internal static string Destination => Live && AccessGrantedPlugin.ShowMapName.Value ? _map : null;

        /// <summary>Reads the raid being loaded. Whatever cannot be read is simply not mentioned.</summary>
        internal static void Read(RaidSettings raid, IEftSession session)
        {
            _known = false;
            _map = _name = _clock = _season = _weather = null;
            _light = Light.Unknown;
            Tasks.Clear();
            _taskCount = 0;
            try
            {
                var location = raid?.SelectedLocation;
                string id = location?.Id;
                string key = LoadHistory.MapKey(id);
                if (key == null)
                {
                    return;
                }
                MapNames.TryGetValue(key, out _map);
                _name = _map ?? location.LocalizedName?.ToUpperInvariant();
                _indoors = Indoors.Contains(key);
                if (key == "factory4")
                {
                    _light = id.EndsWith("_night", StringComparison.OrdinalIgnoreCase) ? Light.Night : Light.Day;
                }
                if (session != null)
                {
                    if (!NoClock.Contains(key))
                    {
                        ReadClock(session.GetCurrentLocationTime.ToManaged(), raid.SelectedDateTime == JsonType.EDateTime.PAST);
                    }
                    if (!_indoors && key != "icebreaker")
                    {
                        // (A ship has no trees to speak of.)
                        _season = session.Season.ToString();
                    }
                    if (!raid.IsScav)
                    {
                        ReadTasks(session.Profile, location._Id);
                    }
                }
                _known = true;
            }
            catch (Exception e)
            {
                // Words only: the raid loads the same without them.
                AccessGrantedPlugin.Logger.LogDebug("Raid briefing: " + e.Message);
            }
        }

        private static void ReadClock(DateTime time, bool otherHalf)
        {
            if (otherHalf)
            {
                time = time.AddHours(-12);
            }
            // The raid's clock runs seven times fast and the load takes about a minute.
            time = time.AddMinutes(7);
            int hour = time.Hour;
            _light = hour < 5 || hour >= 22 ? Light.Night : hour < 7 ? Light.Dawn : hour < 20 ? Light.Day : Light.Dusk;
            time = time.AddMinutes(15);
            _clock = $"{time.Hour:00}:{(time.Minute < 30 ? "00" : "30")}";
        }

        private static void ReadTasks(Profile profile, string locationId)
        {
            if (profile?.QuestsData == null || string.IsNullOrEmpty(locationId))
            {
                return;
            }
            foreach (QuestStatusData quest in profile.QuestsData)
            {
                // Only what is still to be done there: not the ones waiting to be handed in.
                if (quest == null || quest.Status != EQuestStatus.Started || !IsSamePlace(quest.Template?.LocationId, locationId))
                {
                    continue;
                }
                _taskCount++;
                string key = quest.Id + " name";
                string name = key.Localized();
                if (!string.IsNullOrEmpty(name) && !name.EndsWith(" name") && name.Length <= 60)
                {
                    Tasks.Add(name.Trim().ToUpperInvariant());
                }
            }
        }

        private static bool IsSamePlace(string a, string b)
        {
            if (string.IsNullOrEmpty(a))
            {
                return false;
            }
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            foreach (string[] ids in SamePlace)
            {
                if (Array.IndexOf(ids, a) >= 0 && Array.IndexOf(ids, b) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The weather was set. The game fills it with made-up weather first and the raid's own
        /// just before it starts, so only what comes in the last steps is passed on.
        /// </summary>
        internal static void NoteWeather(EFT.Weather.IWeatherCurve sky)
        {
            if (!Live || _indoors || sky == null || StartupTracker.Current < (int)StepId.DeployFinal)
            {
                return;
            }
            try
            {
                bool snow = _season == "Winter";
                _weather = sky.Fog >= 0.02f ? "FOG"
                    : sky.Rain >= 0.7f ? (snow ? "HEAVY SNOW" : "HEAVY RAIN")
                    : sky.Rain >= 0.1f ? (snow ? "SNOW" : "RAIN")
                    : sky.Cloudiness >= 0.6f ? "OVERCAST"
                    : sky.Cloudiness < -0.4f ? "CLEAR"
                    : "SCATTERED CLOUD";
            }
            catch (Exception e)
            {
                // Called from the raid's own start: never in its way.
                AccessGrantedPlugin.Logger.LogDebug("Raid briefing: no weather: " + e.Message);
            }
        }

        /// <summary>The raid's weather, for the line under the log: once, when it is known.</summary>
        internal static string TakeWeather()
        {
            string weather = Live ? _weather : null;
            _weather = null;
            if (weather == null)
            {
                return null;
            }
            string where = Destination;
            return $"SITE CONDITIONS{(where != null ? ", " + where : string.Empty)}: {weather}";
        }

        private static readonly Dictionary<Light, string[]> Lines = new Dictionary<Light, string[]>
        {
            {
                Light.Night, new[]
                {
                    "YOUR VISIT FALLS OUTSIDE OFFICE HOURS. THE NIGHT ALLOWANCE HAS BEEN DISCONTINUED. THE NIGHT HAS NOT.",
                    "THE SITE IS UNLIT. TORCHES ARE A PERSONAL EXPENSE AND A PERSONAL RISK.",
                    "NIGHT ACCESS IS APPROVED. PLEASE BE CONSIDERATE OF OTHER CONTRACTORS, WHO ARE LISTENING.",
                    "RECEPTION IS CLOSED AT THIS HOUR. PLEASE LET YOURSELF IN AND, WHERE POSSIBLE, OUT."
                }
            },
            {
                Light.Dawn, new[]
                {
                    "YOU ARE EXPECTED AT FIRST LIGHT. BREAKFAST IS NOT PROVIDED ON SITE.",
                    "EARLY STARTS ARE NOTED IN YOUR FILE. SO ARE EARLY FINISHES.",
                    "THE SUN WILL BE LOW. THE COMPANY IS NOT LIABLE FOR WHAT YOU FAIL TO SEE."
                }
            },
            {
                Light.Day, new[]
                {
                    "THE VISIT IS IN FULL DAYLIGHT. EVERYONE ELSE ON SITE CAN SEE TOO.",
                    "OFFICE HOURS APPLY. SO DOES THE DRESS CODE. THE DRESS CODE IS BODY ARMOUR.",
                    "VISIBILITY IS GOOD. PLEASE KEEP YOURS LOW.",
                    "DAYTIME VISITS ARE BILLED AT THE STANDARD RATE. SO IS WHATEVER HAPPENS DURING THEM."
                }
            },
            {
                Light.Dusk, new[]
                {
                    "THE LIGHT WILL LEAVE BEFORE YOU DO. PLEASE PLAN YOUR EXIT ACCORDINGLY.",
                    "EVENING VISITS TEND TO OVERRUN. TRANSPORT DOES NOT WAIT.",
                    "IT WILL BE DARK BEFORE YOU ARE DONE. FACILITIES HAS BEEN ASKED ABOUT THE LIGHTING."
                }
            },
            {
                Light.Unknown, new[]
                {
                    "PLEASE FAMILIARISE YOURSELF WITH THE EMERGENCY EXITS BEFORE THE EMERGENCY.",
                    "VISITOR BADGES ARE NOT REQUIRED. NOBODY ON SITE IS A VISITOR."
                }
            }
        };

        /// <summary>By the game's season names.</summary>
        private static readonly Dictionary<string, string> Seasons = new Dictionary<string, string>
        {
            { "Summer", "THE GROUNDS ARE OVERGROWN. LANDSCAPING HAS BEEN SUSPENDED." },
            { "Autumn", "THE LEAVES HAVE TURNED. GREEN WORKWEAR NO LONGER BLENDS IN." },
            { "AutumnLate", "THE TREES ARE BARE. COVER HAS BEEN REDUCED IN LINE WITH THE BUDGET." },
            { "Winter", "SNOW ON SITE. SLIPS ARE NOT COVERED." },
            { "SpringEarly", "THE SITE IS THAWING. PLEASE WIPE YOUR BOOTS BEFORE EXTRACTION." },
            { "Spring", "THE GROUNDS ARE TURNING GREEN. RESEARCH SAYS THIS IS NORMAL." }
        };

        /// <summary>Makes the raid load's one notice about the raid itself: where and when, and the tasks to do there or else the season.</summary>
        internal static void Apply(Variant variant, System.Random random)
        {
            if (!Live || variant.Notices == null || variant.Notices.Length == 0)
            {
                return;
            }
            string name = AccessGrantedPlugin.ShowMapName.Value ? _name : null;
            string tasks = TaskLine(random);
            string body;
            if (_light == Light.Unknown && string.IsNullOrEmpty(name))
            {
                if (tasks == null)
                {
                    return;
                }
                body = tasks;
            }
            else
            {
                string head = _clock != null ? $"SITE VISIT{(name != null ? ", " + name + "," : string.Empty)} AROUND {_clock} LOCAL. "
                    : name != null ? $"SITE VISIT, {name}. " : string.Empty;
                body = head + Archive.PickLine("brief", Lines[_light], random);
                string more = tasks ?? (_season != null && Seasons.TryGetValue(_season, out string season) ? season : null);
                if (more != null)
                {
                    body += " " + more;
                }
            }
            variant.Notices[0] = new Notice
            {
                At = variant.Notices[0].At,
                Kind = NoticeKind.Memo,
                From = "FIELD TRAVEL DESK",
                Body = body
            };
        }

        private static string TaskLine(System.Random random)
        {
            if (_taskCount == 0)
            {
                return null;
            }
            string quest = AccessGrantedPlugin.ShowMapName.Value && Tasks.Count > 0 ? Tasks[random.Next(Tasks.Count)] : null;
            return quest == null
                ? _taskCount == 1 ? "ONE OF YOUR OPEN ASSIGNMENTS IS AT THIS SITE. PLEASE COMPLETE IT WHILE YOU ARE THERE."
                    : $"{_taskCount} OF YOUR OPEN ASSIGNMENTS ARE AT THIS SITE. PLEASE COMBINE TRIPS."
                : _taskCount == 1 ? $"YOUR ASSIGNMENT \"{quest}\" IS AT THIS SITE. PLEASE COMPLETE IT WHILE YOU ARE THERE."
                    : $"{_taskCount} OF YOUR OPEN ASSIGNMENTS ARE AT THIS SITE, \"{quest}\" AMONG THEM. PLEASE COMBINE TRIPS.";
        }
    }
}
