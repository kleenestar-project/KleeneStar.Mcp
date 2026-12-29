using KleeneStar.Calendar;
using KleeneStar.Core;
using KleeneStar.Core.WebContent;
using KleeneStar.Mcp.Test.Fixture;
using KleeneStar.Mcp.WebManager;
using KleeneStar.Model.Entities;
using KleeneStar.Poll;
using System.Globalization;
using System.Text.Json;
using WebExpress.WebCore.WebMessage;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Mcp.Test.WebTool
{
    /// <summary>
    /// Tests of the tools creating objects of the kinds other plugins bring: appointments and
    /// polls.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestMcpKindTools
    {
        /// <summary>
        /// Builds the fixture with an appointment class, a poll class and a room to book, and
        /// connects the plugins' managers as their start does.
        /// </summary>
        /// <param name="database">The database.</param>
        private static void Initialize(string database)
        {
            McpHubFixture.Initialize(database);

            using (var db = InMemoryDbContextFactory.Create(database))
            {
                var room = Guid.NewGuid();

                db.Classes.AddRange
                (
                    new Class { Id = Guid.NewGuid(), Name = "Meeting", WorkspaceId = McpHubFixture.WorkspaceId, Kind = ObjectKind.Appointment },
                    new Class { Id = Guid.NewGuid(), Name = "Survey", WorkspaceId = McpHubFixture.WorkspaceId, Kind = ObjectKind.Poll },
                    new Class { Id = room, Name = "Room", WorkspaceId = McpHubFixture.WorkspaceId, Kind = ObjectKind.Asset }
                );
                db.Objects.Add(new ObjectEntity { Id = Guid.NewGuid(), Key = "DEV-10", Summary = "Room 4.12", WorkspaceId = McpHubFixture.WorkspaceId, ClassId = room, Kind = ObjectKind.Asset, Created = DateTime.UtcNow, Updated = DateTime.UtcNow });
                db.SaveChanges();
            }

            CalendarHub.AppointmentManager.Connect();
            PollHub.PollManager.Connect();
        }

        /// <summary>
        /// Creates an object and returns it.
        /// </summary>
        /// <param name="tool">The tool.</param>
        /// <param name="arguments">The arguments.</param>
        /// <returns>The object and what the tool answered about its kind.</returns>
        private static (ObjectEntity Object, JsonElement Details) Create(string tool, object arguments)
        {
            var (failed, text, result) = McpHubFixture.Call(tool, arguments);

            Assert.False(failed, text);

            using (CoreHub.SessionManager.BeginIdentity(McpHubFixture.UserId))
            {
                return (CoreHub.ObjectManager.GetObjectByKey(result.GetProperty("key").GetString()), result.GetProperty("details"));
            }
        }

        /// <summary>
        /// Returns how many objects there are, whoever may see them.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <returns>The number.</returns>
        private static int Count(string database)
        {
            using var db = InMemoryDbContextFactory.Create(database);

            return db.Objects.Count();
        }

        /// <summary>
        /// Returns the texts of a list.
        /// </summary>
        /// <param name="element">The list.</param>
        /// <returns>The texts.</returns>
        private static IEnumerable<string> Texts(JsonElement element)
        {
            return element.EnumerateArray().Select(x => x.GetString());
        }

        /// <summary>
        /// An appointment is created with its time, series, people and resources, in the name of
        /// the caller, who organizes it.
        /// </summary>
        [Fact]
        public void Appointment()
        {
            Initialize(nameof(Appointment));

            var (created, details) = Create("create_appointment", new
            {
                workspace = "DEV",
                summary = "Planning",
                description = "a <b> & c",
                start = "2031-01-13T14:00",
                end = "2031-01-13T15:30",
                timeZone = "Europe/Berlin",
                location = "Berlin",
                recurrence = "FREQ=WEEKLY;BYDAY=MO;COUNT=10",
                participants = new[] { "Max Power" },
                guests = new[] { "Jane Doe <jane@example.com>" },
                resources = new[] { "DEV-10" }
            });

            Assert.Equal((ObjectKind.Appointment, "Planning", (Guid?)McpHubFixture.UserId), (created.Kind, created.Summary, created.CreatorId));

            var schedule = CalendarHub.AppointmentManager.GetSchedule(created.Id);

            Assert.Equal(new DateTime(2031, 1, 13, 13, 0, 0), schedule.Start);
            Assert.Equal(new DateTime(2031, 1, 13, 14, 30, 0), schedule.End);
            Assert.Equal((false, "Berlin", (Guid?)McpHubFixture.UserId), (schedule.AllDay, schedule.Location, schedule.OrganizerId));
            Assert.Contains("COUNT=10", schedule.Recurrence);

            var participants = CalendarHub.AppointmentManager.GetParticipants(created.Id);

            Assert.Equal(3, participants.Count);
            Assert.Equal(AppointmentResponse.Accepted, participants.Single(x => x.IdentityId == McpHubFixture.UserId).Response);
            Assert.Equal(AppointmentResponse.Pending, participants.Single(x => x.IdentityId == McpHubFixture.OtherId).Response);
            Assert.Equal("jane@example.com", participants.Single(x => x.IdentityId is null).Email);
            Assert.Single(CalendarHub.AppointmentManager.GetResources(created.Id));

            Assert.Equal("2031-01-13T14:00+01:00", details.GetProperty("start").GetString());
            Assert.Equal("2031-01-13T15:30+01:00", details.GetProperty("end").GetString());
            Assert.Empty(details.GetProperty("conflicts").EnumerateArray());

            var read = McpHubFixture.Call("get_object", new { @object = created.Key });

            Assert.Equal("a <b> & c", read.Result.GetProperty("description").GetString());
            Assert.True(McpHubFixture.Call("get_history", new { @object = created.Key }).Result.GetProperty("items")[0].GetProperty("viaMcp").GetBoolean());
        }

        /// <summary>
        /// A day alone plans whole days, an offset names an instant whatever the zone, and an
        /// appointment without end lasts an hour.
        /// </summary>
        /// <param name="start">The start.</param>
        /// <param name="end">The end.</param>
        /// <param name="allDay">Whether whole days are planned.</param>
        /// <param name="from">The start stored, in UTC.</param>
        /// <param name="to">The end stored, in UTC.</param>
        [Theory]
        [InlineData("2031-07-14", null, true, "2031-07-13 22:00", "2031-07-14 22:00")]
        [InlineData("2031-07-14", "2031-07-16", true, "2031-07-13 22:00", "2031-07-16 22:00")]
        [InlineData("2031-07-14T09:00", null, false, "2031-07-14 07:00", "2031-07-14 08:00")]
        [InlineData("2031-07-14T09:00Z", "2031-07-14T12:00:00.000+02:00", false, "2031-07-14 09:00", "2031-07-14 10:00")]
        public void Appointment_Times(string start, string end, bool allDay, string from, string to)
        {
            Initialize(nameof(Appointment_Times) + start + end);

            var arguments = new Dictionary<string, object> { ["workspace"] = "DEV", ["summary"] = "Planning", ["start"] = start, ["timeZone"] = "Europe/Berlin" };

            if (end is not null)
            {
                arguments["end"] = end;
            }

            var (created, details) = Create("create_appointment", arguments);
            var schedule = CalendarHub.AppointmentManager.GetSchedule(created.Id);

            Assert.Equal(allDay, schedule.AllDay);
            Assert.Equal(from, schedule.Start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            Assert.Equal(to, schedule.End.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));

            if (allDay)
            {
                Assert.Equal((start, end ?? start), (details.GetProperty("start").GetString(), details.GetProperty("end").GetString()));
            }
        }

        /// <summary>
        /// What cannot be read is refused with the reason, and nothing is created.
        /// </summary>
        /// <param name="arguments">The arguments besides workspace and summary, as JSON.</param>
        /// <param name="reason">What the refusal names.</param>
        [Theory]
        [InlineData("""{}""", "'start' is missing")]
        [InlineData("""{"start":"tomorrow"}""", "does not take 'tomorrow'")]
        [InlineData("""{"start":"14.07.2031 09:00"}""", "does not take")]
        [InlineData("""{"start":"2031-07-14T09:00","end":"2031-07-14T08:00"}""", "before the start")]
        [InlineData("""{"start":"2031-07-14","end":"2031-07-13"}""", "before the start")]
        [InlineData("""{"start":"2031-07-14","end":"2031-07-14T10:00"}""", "both days or both times")]
        [InlineData("""{"start":"2031-07-14","timeZone":"Mars/Olympus"}""", "time zone 'Mars/Olympus'")]
        [InlineData("""{"start":"2031-07-14","recurrence":"FREQ=SOMETIMES"}""", "recurrence")]
        [InlineData("""{"start":"2031-07-14","participants":["Nobody"]}""", "account 'Nobody'")]
        [InlineData("""{"start":"2031-07-14","resources":["DEV-1"]}""", "asset 'DEV-1'")]
        [InlineData("""{"start":"2031-07-14","resources":["DEV-3"]}""", "asset 'DEV-3'")]
        [InlineData("""{"start":"2031-07-14","class":"Survey"}""", "Meeting")]
        [InlineData("""{"start":"2031-07-14","fields":{"Unknown":"x"}}""", "no field 'Unknown'")]
        public void Appointment_Refused(string arguments, string reason)
        {
            var database = nameof(Appointment_Refused) + arguments;

            Initialize(database);

            Refuse(database, "create_appointment", arguments, reason);
        }

        /// <summary>
        /// A busy participant is told about; a resource that is taken is refused, unless it is
        /// booked anyway.
        /// </summary>
        [Fact]
        public void Appointment_Conflicts()
        {
            Initialize(nameof(Appointment_Conflicts));

            var arguments = new Dictionary<string, object>
            {
                ["workspace"] = "DEV",
                ["summary"] = "First",
                ["start"] = "2031-07-14T09:00",
                ["timeZone"] = "Europe/Berlin",
                ["resources"] = new[] { "DEV-10" }
            };
            var first = Create("create_appointment", arguments).Object;
            var count = Count(nameof(Appointment_Conflicts));

            arguments["summary"] = "Second";
            arguments["start"] = "2031-07-14T09:30";

            var refused = McpHubFixture.Call("create_appointment", arguments);

            Assert.True(refused.Failed);
            Assert.Contains("Room 4.12", refused.Text);
            Assert.Equal(count, Count(nameof(Appointment_Conflicts)));

            arguments["ignoreConflicts"] = true;

            Assert.Single(CalendarHub.AppointmentManager.GetResources(Create("create_appointment", arguments).Object.Id));

            arguments.Remove("resources");
            arguments.Remove("ignoreConflicts");
            arguments["start"] = "2031-07-14T09:15";
            arguments["end"] = "2031-07-14T09:20";

            var conflict = Assert.Single(Create("create_appointment", arguments).Details.GetProperty("conflicts").EnumerateArray());

            Assert.Equal(("Erika Mustermann", first.Key), (conflict.GetProperty("subject").GetString(), conflict.GetProperty("appointment").GetString()));
        }

        /// <summary>
        /// A member of a tenant invites the own colleagues only.
        /// </summary>
        [Fact]
        public void Appointment_StaysWithinTheTenant()
        {
            Initialize(nameof(Appointment_StaysWithinTheTenant));

            using (var db = InMemoryDbContextFactory.Create(nameof(Appointment_StaysWithinTheTenant)))
            {
                var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Customer" };

                db.Tenants.Add(tenant);
                db.Identities.First(x => x.Id == McpHubFixture.UserId).TenantId = tenant.Id;
                db.SaveChanges();
            }

            Refuse(nameof(Appointment_StaysWithinTheTenant), "create_appointment", """{"start":"2031-07-14","participants":["Max Power"]}""", "account 'Max Power'");
        }

        /// <summary>
        /// A decision is created with its options and rules and takes votes.
        /// </summary>
        [Fact]
        public void Poll_Decision()
        {
            Initialize(nameof(Poll_Decision));

            var deadline = DateTime.UtcNow.Date.AddDays(30);
            var (created, details) = Create("create_poll", new
            {
                workspace = "DEV",
                @class = "Survey",
                summary = "Which colour?",
                type = "decision",
                options = new[] { "Red\nor orange", "Blue" },
                multipleChoice = true,
                anonymous = true,
                deadline = deadline.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                timeZone = "UTC"
            });

            Assert.Equal((ObjectKind.Poll, "Which colour?"), (created.Kind, created.Summary));

            var poll = PollHub.PollManager.GetPoll(created.Id);

            Assert.Equal(("decision", true, true, false), (poll.Type, poll.MultipleChoice, poll.Anonymous, poll.HideResults));
            Assert.Equal(deadline.AddHours(23).AddMinutes(59), poll.Deadline);
            Assert.Equal(["Red or orange", "Blue"], PollHub.PollManager.GetOptions(created.Id).Select(x => x.Text));
            Assert.Equal(["Red or orange", "Blue"], Texts(details.GetProperty("options")));

            var answers = PollHub.PollManager.GetOptions(created.Id).ToDictionary(x => x.Id, _ => PollAnswer.Yes);

            Assert.Equal(2, PollHub.PollManager.Vote(created.Id, McpHubFixture.OtherId, answers).Count);
        }

        /// <summary>
        /// A schedule poll reads its dates in the zone of the call and answers them the way they
        /// are written.
        /// </summary>
        [Fact]
        public void Poll_Schedule()
        {
            Initialize(nameof(Poll_Schedule));

            var (created, details) = Create("create_poll", new
            {
                workspace = "DEV",
                summary = "When do we meet?",
                type = "schedule",
                options = new[] { "2031-07-14 14:00 - 15:30 | Room 4.12", "2031-07-15T09:00", "2031-07-16 - 2031-07-17" },
                timeZone = "Europe/Berlin"
            });
            var options = PollHub.PollManager.GetOptions(created.Id);

            Assert.Equal(("schedule", true), (PollHub.PollManager.GetPoll(created.Id).Type, PollHub.PollManager.GetPoll(created.Id).AllowMaybe));
            Assert.Equal(new DateTime(2031, 7, 14, 12, 0, 0), options[0].Start);
            Assert.Equal(new DateTime(2031, 7, 14, 13, 30, 0), options[0].End);
            Assert.Equal(new DateTime(2031, 7, 15, 7, 0, 0), options[1].Start);
            Assert.True(options[2].AllDay);
            Assert.Equal(["2031-07-14 14:00 - 15:30 | Room 4.12", "2031-07-15 09:00 - 10:00", "2031-07-16 - 2031-07-17"], Texts(details.GetProperty("options")));
        }

        /// <summary>
        /// A poll nobody could vote on is refused with the reason, and nothing is created.
        /// </summary>
        /// <param name="arguments">The arguments besides workspace and summary, as JSON.</param>
        /// <param name="reason">What the refusal names.</param>
        [Theory]
        [InlineData("""{"type":"decision"}""", "'options' is missing")]
        [InlineData("""{"type":"guess","options":["A","B"]}""", "one of: schedule, decision")]
        [InlineData("""{"type":"decision","options":["A"," a "]}""", "at least 2")]
        [InlineData("""{"type":"schedule","options":[]}""", "at least 1")]
        [InlineData("""{"type":"schedule","options":["03/04/2031"]}""", "03/04/2031")]
        [InlineData("""{"type":"schedule","options":["2031-07-14 14:00Z"]}""", "cannot be read")]
        [InlineData("""{"type":"schedule","options":["2031-07-14 14:00 - 13:00"]}""", "cannot be read")]
        [InlineData("""{"type":"decision","options":["A","B"],"deadline":"2020-01-01"}""", "lie ahead")]
        [InlineData("""{"type":"decision","options":["A","B"],"deadline":"soon"}""", "does not take 'soon'")]
        [InlineData("""{"type":"decision","options":["A","B"],"class":"Meeting"}""", "Survey")]
        public void Poll_Refused(string arguments, string reason)
        {
            var database = nameof(Poll_Refused) + arguments;

            Initialize(database);

            Refuse(database, "create_poll", arguments, reason);
        }

        /// <summary>
        /// A workspace with several classes of the kind needs one named, a workspace the caller
        /// may not read does not exist, and create_object points to the right tool.
        /// </summary>
        [Fact]
        public void Class_IsChosen()
        {
            const string database = nameof(Class_IsChosen);

            Initialize(database);

            Assert.Contains("create_appointment", McpHubFixture.Call("create_object", new { workspace = "DEV", @class = "Meeting", summary = "x" }).Text);

            using (var db = InMemoryDbContextFactory.Create(database))
            {
                db.Classes.Add(new Class { Id = Guid.NewGuid(), Name = "Trip", WorkspaceId = McpHubFixture.WorkspaceId, Kind = ObjectKind.Appointment });
                db.SaveChanges();
            }

            Refuse(database, "create_appointment", """{"start":"2031-07-14"}""", "Meeting, Trip");
            Create("create_appointment", new { workspace = "DEV", @class = "trip", summary = "x", start = "2031-07-14" });

            Assert.Contains("no workspace 'SECRET'", McpHubFixture.Call("create_poll", new { workspace = "SECRET", summary = "x", type = "decision", options = new[] { "A", "B" } }).Text);
        }

        /// <summary>
        /// When the kind's part of a new object cannot be stored, the answer names the object, so
        /// that the client does not create it twice.
        /// </summary>
        [Fact]
        public void Incomplete_IsToldApart()
        {
            Initialize(nameof(Incomplete_IsToldApart));
            ((McpToolManager)McpHub.ToolManager).Register(new BrokenCreator());

            var (failed, text, _) = McpHubFixture.Call("create_poll", new { workspace = "DEV", summary = "x" });

            Assert.True(failed);
            Assert.Contains("DEV-11 was created", text);
            Assert.DoesNotContain("out of order", text);
            Assert.False(McpHubFixture.Call("get_object", new { @object = "DEV-11" }).Failed);
        }

        /// <summary>
        /// Calls a tool that has to refuse and to leave everything as it is.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="tool">The tool.</param>
        /// <param name="arguments">The arguments besides workspace and summary, as JSON.</param>
        /// <param name="reason">What the refusal names.</param>
        private static void Refuse(string database, string tool, string arguments, string reason)
        {
            var all = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(arguments).ToDictionary(x => x.Key, x => (object)x.Value);
            var count = Count(database);

            all["workspace"] = "DEV";
            all["summary"] = "Refused";

            var (failed, text, _) = McpHubFixture.Call(tool, all);

            Assert.True(failed, text);
            Assert.Contains(reason, text);
            Assert.Equal(count, Count(database));
        }

        /// <summary>
        /// A creator whose part cannot be stored.
        /// </summary>
        private sealed class BrokenCreator : IObjectKindCreator
        {
            /// <summary>
            /// Gets the kind.
            /// </summary>
            public string Kind => ObjectKind.Poll;

            /// <summary>
            /// Gets the description.
            /// </summary>
            public string Description => "Breaks.";

            /// <summary>
            /// Gets the arguments.
            /// </summary>
            public IReadOnlyList<ObjectArgument> Arguments => [];

            /// <summary>
            /// Accepts everything and stores nothing.
            /// </summary>
            /// <param name="arguments">The arguments.</param>
            /// <param name="request">The request.</param>
            /// <param name="identityId">The acting identity.</param>
            /// <returns>What fails.</returns>
            public Func<ObjectEntity, object> Prepare(IObjectArguments arguments, IRequest request, Guid identityId)
            {
                return _ => throw new InvalidOperationException("The database is out of order.");
            }
        }
    }
}
