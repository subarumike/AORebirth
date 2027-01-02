# Organization and Raid Chatbot Control Plane

Status: local experimental foundation. `Tools/ChatbotControl` contains an
in-memory controller integrated with BeBot `AorCoverage` and ChatEngine channel
operations. The owner reports successful local live tests of organization and
raid coverage, isolation, capacity, grace, failover, leader transfer and
controller restart. The disposable bot supervisor was added afterwards and has
only been checked with stand-in PHP processes, not real BeBot bots. This is not
production acceptance or deployment. Durable
state, stronger release confirmation and per-resource module state remain open.
The planned deployment keeps bots and controller on the same host. The supplied
BotLab engine patch is not applied.

## 1. Purpose

Coordinate a pool of external AO chatbots so that eligible organizations and
active raids receive coverage. Organization and raid pools are independent. The
controller assigns each eligible resource to one available bot, asks that bot
to join the relevant AO channels, tracks the result, and releases the assignment
when coverage is no longer desired.

This is control-plane coordination, not gameplay logic, a replacement chat
engine, or a feature of the PORK exporter. It must not make the controller an
authority for organization membership, online presence, raid composition, or AO
chat-channel semantics.

## 2. Recommended deployment boundary

Run the controller as a separate, long-lived service process. Do not embed its
pool management or remote-bot connections in LoginEngine, ChatEngine,
ZoneEngine_New, WorldEngine, or PORK.

The engines own their existing runtime facts. The current controller polls the
character DAO and World status; event delivery is future work. It owns bot
availability, pool membership, assignment and reconciliation in memory, not
durable leases or fencing. Bot-specific integration owns the AO connection and
channel join/leave operations.

The controller runs as an independently configured process and accepts local
HTTP requests only. The planned production topology keeps BeBot instances and
the controller on the same host; remote BeBot agents are not in scope. The MySQL
server used for organization presence is configured independently and may be on
another host. A remote database connection requires appropriate transport security
and network restrictions.

### Repository placement

The standalone controller is implemented under `Tools/ChatbotControl/`, with
`Program.cs` as its entrypoint. The existing PORK work is a separate read-only
exporter under `Tools/PorkForAor`; it does not own bot allocation.

The BeBot `aor-context` branch supplies the `Modules/Aor/AorCoverage.php`
integration. The earlier fixed-resource helpers are retained as disabled
`_AorOrg.php` and `_AorRaid.php` modules; their underscore prefix prevents
automatic loading. They are separate from pooled coverage.

The `Modules/Irc.php` implementation provides relevant prior art: it keeps a
separate IRC client in the module, registers with BeBot's timer, checks the
socket from its cron callback, and has disconnect/reconnect handling. The owner
reports this module is running in production across four bots, with each bot
serving a different guild. In that deployment, the IRC connection is stable
through the scheduled daily reboot (about 23 hours 59 minutes); rare drops
usually recover through the module's repeated reconnect attempts and grace time,
with manual intervention almost never needed. This is strong operational
precedent for a BeBot-module-owned persistent controller connection and its
reconnect lifecycle, based on the owner's production experience. It does not
prove the new controller protocol, TLS/WebSocket implementation, or its
configuration; those still need to be chosen and validated.

The current BeBot integration reuses its AO connection and periodically polls
the local controller. The IRC precedent does not prove this polling protocol or
production behavior. A companion process is not indicated unless BeBot's
supported module interfaces prove insufficient.

## 3. Components and ownership

### 3.1 State producers

- **Organization presence:** the engine that owns the authoritative online
  presence and organization/channel behavior should report when an organization
  changes eligibility. The current PORK online export is a read model refreshed
  on a periodic tick; it can support observation or reconciliation, but should
  not be the primary command-delivery mechanism.
- **Raid lifecycle:** the runtime owner of raid/team state and its channel should
  report creation, membership changes, and dissolution. Determine that exact
  owner and stable raid identity before implementation; do not infer raid state
  from organization presence.
- Producers report facts or desired coverage, not which bot should handle it.
  They must not carry bot credentials or make pool-balancing decisions.

### 3.2 Controller

The controller is the single coordinator for its configured pools. It polls the
DAO and World status, computes eligibility, allocates resources to available bots
and returns desired channel assignments. It tracks bot-reported joins and releases
and detects stale bots. Assignments are in memory; durable leases and independent
server-side confirmation are not implemented.

It does not connect to AO client sessions, impersonate an owner/admin character,
or decide whether an AO character is actually online or in a raid.

### 3.3 Bot-agent

Each BeBot instance runs the bot-agent adapter as a PHP module under the
reported `Modules/Aor` integration. For ordinary freshness requirements, scheduled
module/cron callbacks can authenticate as one configured bot, report
health/capacity, poll for desired assignments, apply them through BeBot's
existing AO chat session, and report the observed outcome. This reuses the
primary character connection to ChatEngine; it does not create another game
socket. Other BeBot sockets or REST integrations (such as IRC or Discord) remain
independent. If measured latency or delivery requirements justify it, the same
module may instead maintain a persistent authenticated controller connection,
using a BeBot-supported socket lifecycle similar in principle to its IRC module.

A companion process is only a fallback if BeBot's supported module lifecycle or
chat APIs cannot reliably perform the required operations. Authentication is part
of the local controller protocol; no separate auth service is implemented.
Recurring synchronization, join and leave have been exercised in the local trial,
but independently verified server-side membership remains future work.


## 4. Communication model

The controller polls organization presence from MySQL and raid state from the
local World status endpoint. The BeBot module periodically sends a bearer-token
authenticated HTTP request to the controller on localhost and receives its desired
channels. This local HTTP interface is not a public API and must not be exposed
to the network. Future producer events are not implemented.

A separate restricted health/status surface may be considered later. Do not expose
administrative reassignment or credential operations on an unauthenticated route.

### Authentication and authorization

- The current localhost endpoint uses a shared bearer token; it does not bind
  credentials to individual bots or pools. Protect local processes and settings,
  and review credential isolation and rotation before production.
- Never use an in-game `/tell` as authentication or as the control protocol.
  A simulated tell relies on game presence and character permissions and does
  not provide reliable delivery or acknowledgement semantics.
- Keep secrets out of source control, exported PORK data, ordinary logs, and
  command payloads. Record identity and outcome, not credential material.

## 5. Desired-state protocol and reliability

Treat assignments as desired state, not as fire-and-forget `join` and `leave`
messages. A conceptual assignment is keyed by `(pool, resource type, resource
ID)` and contains a generation/revision, selected bot, desired channels, and a
lease/expiry. A bot acknowledges states such as `accepted`, `active`, `releasing`,
`released`, or `failed`, with a reason safe for operational logs.

- Repeating the same generation is idempotent. A stale generation cannot
  override a newer one.
- The controller records an assignment before dispatch and only counts it as
  active after an agent acknowledgement that the requested channel operation
  succeeded.
- A lost acknowledgement must be safe to retry. The agent should reconcile
  the requested channel state, not blindly repeat side effects.
- Heartbeats renew agent liveness and assignment leases. On disconnect, mark the
  bot unavailable after a bounded timeout, then reassign affected resources
  according to policy.
- On startup or reconnection, producers send a current snapshot and agents report
  their observed assignments. The controller reconciles these with its stored
  desired state; it must not assume that a previous in-memory assignment remains
  valid.
- Periodic source reconciliation repairs missed transitions. The controller
  must distinguish stale/unknown source data from a confirmed empty state;
  missing or expired data must not silently mean "no members" or "raid
  dissolved".
- Retain enough assignment state to prevent double ownership across controller
  restarts. Select the smallest durable store compatible with the hosting
  environment; do not add a game-database schema or write controller state into
  gameplay tables without a separately approved need.

## 6. Eligibility and allocation

- Organization: eligible with at least one online human. Its load is the
  current number of online humans, summed across all organizations assigned to
  the same bot. Capacity is a configurable human-count planning limit, not a
  response-time guarantee.
- Raid: eligible with at least two members reported by World. Its load is one
  raid per bot; raid capacity is configured independently of organization capacity.
- Both types retain the assignment for a configurable grace period after they
  become ineligible; the initial default is 60 seconds. Eligibility returning
  during grace cancels release. Unknown or absent source data must not start or
  advance the grace period.

The in-memory planner permits multiple resources per bot and picks
an available matching-pool bot with sufficient remaining capacity using the
lowest post-assignment load/capacity ratio and a deterministic identity
tie-break. An existing organization that grows above capacity stays assigned;
no additional resources go to that bot until it has capacity again. A resource
that cannot fit remains unassigned; automatic overload and rebalancing are not
implemented. The last nonzero load stays reserved through grace and release.
The controller normally frees capacity after the bot stops reporting the released
channel. A timed-out bot's assignments are instead dropped for reassignment;
that timeout does not prove that the old bot left.

The planner is in memory; its process-local generations do not fence stale work
across restarts. The owner has tested multi-org and multi-raid routing locally.
Consent, server-confirmed joins and leaves, restart recovery and failure handling
need further review before production use.

The `world-status` console command reads the existing WorldEngine loopback status
endpoint and reports team/raid IDs and member counts without initiating any
assignment or channel operation:

```cmd
dotnet run --project Tools\ChatbotControl\ChatbotControl.csproj -- world-status
```

For continuous read-only monitoring, replace `world-status` with `world-watch`.
Use `raid-watch` instead to print a raid baseline and subsequent observed raid
appearances, disappearances and member-count changes. Both refresh every five
seconds, report an unavailable source, and retry until stopped with Ctrl+C.
After an error, World recovery or an epoch change, `raid-watch` discards its old
baseline rather than inventing transitions across an unknown interval. Polling
can miss changes between snapshots; an absent raid is not proof of a disband.
These monitors are not the eventual controller service.

The optional URL argument must be a loopback IP HTTP `/status` endpoint; the
default is `http://127.0.0.1:7601/status`. None of the commands starts WorldEngine.
World's recovering flag is displayed explicitly. This diagnostic is not an org
presence source, does not verify bot/human membership, and is not connected to the
planner; no coverage decision may be inferred from its output.

### Organization presence investigation

The preferred source is engine state, independent of the PORK exporter and its
configurable tick. ChatEngine tracks accepted chat sessions, marks sessions using
bot authentication, and joins organization channels at login or when the zone
reports a membership change. These channel memberships are useful observations,
not a complete authoritative count of online players: a game session can outlive
its chat connection, channel joins and disconnects happen separately from session
registration, and bots can join organization channels. World owns character
leases but its current status does not include organization membership and its
lease list is capped at 500. PORK reads database online flags but does not
identify human sessions separately.

The `org-watch` command reads the grouped count through the character DAO.
`org-watch` and `bot-control` share `CHATBOT_CONTROL_DB`, a MySQL connection
string with configurable server, port, database, user and password. A nonempty
database name is required; no host or database-name allowlist is imposed. The
owner authorized read-only access to the local `aorebirth_new` database for the
trial; this does not authorize connecting to production. Use a database account
with SELECT-only permissions. Configure it in the launching process, without
committing credentials or recording them in logs:

```powershell
$env:CHATBOT_CONTROL_DB = 'Server=<host>;Port=<port>;Database=<database>;User ID=<read-only-user>;Password=<password>'
$env:CHATBOT_CONTROL_BOT_IDS = '<comma-separated bot character IDs, or none>'
$env:CHATBOT_CONTROL_ORG_INTERVAL_SECONDS = '60'
dotnet run --project Tools\ChatbotControl\ChatbotControl.csproj -- org-watch
```

For a remote database, configure verified TLS and restrict network access in
accordance with the database deployment; do not rely on the local HTTP binding to
secure the database connection. Connection and command timeouts are five seconds.
The interval is optional (1 to 86400 seconds, default 60). These settings may
also come from the `.env` file described below. The bot ID setting is required unless pool bots
are listed there; `none` is an explicit declaration that there are no bots to
exclude. The operator must provide the complete bot identity set, including bots
not managed by the supervisor. Reconciliation prints a
baseline and subsequent count changes, and discards the baseline on a database
error. The online flag may be stale during engine recovery and is not proof of a
human session. The owner confirmed periodic monitoring against the local database;
query cost under representative load remains unmeasured. No assignments or
channel operations are performed.

The intended monitor will also react to post-commit presence or organization
membership changes and coalesce bursts. This event transport, trusted dynamic
bot identity source and comprehensive recovery handling are not implemented.
`org-watch` only polls for diagnostics; `bot-control` independently polls the
same DAO and feeds the planner. The existing private BotService handles scoped
chat operations, but does not publish the required notifications or a complete
organization-presence snapshot. Login, zone snapshots and chat can all write online
state, and organization membership changes also have caller-owned transactions.
Any notification must follow the actual commit, not a DAO call that may still be
inside an uncommitted caller transaction. Reconciliation remains necessary for
missed notifications and ambiguous commit outcomes.

## 7. Channel operations and secret handling

A resource assignment may require multiple organization channels (for example,
organization messaging and guild chat) or the raid channel. Keep channel
identifiers and names supplied by the authoritative runtime/configuration;
never derive them from display names or accept arbitrary channel targets from an
untrusted producer. The agent validates that a requested target is within its
allowed operations before invoking the chatbot platform.

Do not assume the bot can join a channel simply because the controller requested
it. Membership permissions, channel identity, rate limits, reconnect behavior,
and the chatbot platform's supported extension API must be verified for the
chosen bots. The acknowledgement should reflect the actual result and identify
partial success where one of several channels failed.

## First local trial: `bot-control`

Implemented scope is channel assignment only: join, leave and reply routing.
It polls (organizations per `CHATBOT_CONTROL_ORG_INTERVAL_SECONDS`, World raids
every 5 seconds); event delivery, durable state and per-resource module state
(`!loot`, `!online`) are not implemented. Remote bot agents are not in scope.

Controller: set the `org-watch` variables plus `CHATBOT_CONTROL_TOKEN` (16+
characters), then run `ChatbotControl bot-control`. Optional:
`CHATBOT_CONTROL_PORT` (7610), `CHATBOT_CONTROL_GRACE_SECONDS` (60).

Capacity counts online members for an orgbot and raids for a raidbot. An existing
org assignment is retained if its online count grows beyond capacity. An org or
raid left uncovered for 15 seconds is reported once as a console `WARNING`.
An assignment awaiting a join confirmation for 15 seconds is also reported;
loss of a previously reported join is logged and returns it to pending.

BeBot (`Modules/Aor/AorCoverage.php`): use a bot character without its own org.
Set the BeBot settings `Aor.CoverageURL` (locally `http://localhost:7610`),
`Aor.CoverageToken` (matching the controller secret), and `Aor.CoverageMax`
(default 50). The module activates for AOR when URL and token are nonempty; an
invalid token does not prevent activation, but sync fails. The pool follows
`$guildbot`; in coverage mode configured `$guild_id` and `$raid_id` are ignored,
and org roster updates are disabled. Keep tokens out of source control.

A local `SQLiteCustom.php` may initialize these settings during `SQLitExpress.php`
creation of a new SQLite database. It is not reapplied when that database already
exists. The module reads settings at construction, so restart the bot after changes.

For a message on a covered channel the sender temporarily has MEMBER (org),
GUEST (raid) or LEADER (current World raid leader) access. Nothing is stored,
bans still apply and tells are unaffected.

Wire format: `POST /sync` with a bearer token,
`{"bot","pool","capacity","joined":[ids]}` returning
`{"channels":[ids],"leaders":{"raidId":characterId}}`.
"Joined" means the bot reports an announced channel. A release is confirmed
when the bot stops reporting it after sending the leave; this is not an independent
server-side membership confirmation. After 20 seconds without a sync, the bot is
unavailable for new work but its assignments remain reserved. For a supervised
process, the controller requests termination and releases assignments only after
observing its exit. If termination cannot be confirmed, it retains the process,
assignments and files and alerts the operator. An unsupervised stale bot retains
its assignments until it syncs again or an operator intervenes; it is not killed.

The agent attempts to leave after 15 seconds without a controller, but a stalled
agent cannot do so until it runs again. Process exit is not an independent
confirmation of server-side session disconnection; controller restart also loses
in-memory assignments. These measures reduce overlap but do not fence sessions.
ChatEngine treats a bot's organization or raid channel data set with mute flags
as a leave; its matching of both byte orders also needs review for ID collisions.

## Supervisor and disposable pool

Status: the owner reports that the supervisor worked with real BeBot bots locally;
the subsequent cautious failover changes require separate live validation. The goal
is minimal command support for every organization and raid, with nothing for
players to install. Bots needing history or fixed access (help bot, permanent
raidbots) stay outside the pools and are not managed by the controller.

### Processes

Only the controller is a service (one `systemd` unit on Linux, a console process
for local Windows work). Bots are plain PHP child processes of the controller,
with no per-bot service, `screen`, cron entry or launch script. The supervisor
is separate from allocation and optional, so manually started bots can still
register. Children must not outlive the controller: the `systemd` unit's default
cgroup kill on Linux, a Job Object on Windows.

### Configuration

Copy the tracked `Tools/ChatbotControl/env.dist` to a gitignored `.env` beside it,
or beside the built executable. The controller looks in the current directory
and then the executable's directory, each with its parents. The file holds the
`CHATBOT_CONTROL_*` settings and the launch settings; real environment variables
take precedence and `CHATBOT_CONTROL_ENV_FILE` selects another file. An empty
`BEBOT_PATH` disables the supervisor, leaving bots to be started manually. AOR
allows several characters of one account to be connected, so each pool needs one
account and a list of pre-created characters (level 0, no organization). See
`env.dist` for all keys and defaults. The guild bot flag follows the pool, and
the guild and raid IDs are always passed as `-1`.

Restrict access to `.env` and never log its secrets. The character IDs of listed
bots are read through the character DAO and excluded from online counts, so
every listed character must exist.

### Bot lifecycle

Every pool bot is fully disposable:

1. Provision: run `SQLitExpress.php` with `BEBOT_PROVISION_ONLY=1` to generate
   the conf files and the SQLite database from the template and
   `SQLiteCustom.php`. The controller passes its URL, token and the pool's
   capacity as `BEBOT_COVERAGE_URL`, `BEBOT_COVERAGE_TOKEN` and
   `BEBOT_COVERAGE_MAX`.
2. Launch `php -c ./ Main.php <Name>` in the BeBot directory and write its
   output to `log\pool\<name>.log` (previous run in `.log.old`, truncated beyond
   5 MB). The bot is ready at its first `/sync`; it is killed if none arrives
   within `POOL_START_TIMEOUT_SECONDS`.
3. Supervise: the controller replaces the `StartBot.php` loop. An exited bot may
   be relaunched after a delay doubling from 5 to 300 seconds. A bot reporting
   `The bot has been shutdown` stays stopped until the controller restarts.
4. Stop: the controller kills the process tree. There is no graceful shutdown
   request; only bots without assignments are stopped for scaling. A stale
   supervised bot is stopped even with assignments, which remain reserved until
   its process exit is observed. An unconfirmed stop blocks its relaunch.
5. Delete that bot's conf files, `Modules.ini` and SQLite database before
   provisioning and after confirmed process exit, including crashes. A cleanup
   error blocks relaunch and is reported. Only logs are kept.

The first launch waits 10 seconds after startup. Never run two processes for one
character: stop manually started bots using listed names before enabling the
supervisor. Existing files of listed bots are deleted; files of other bots are
not touched.

In-game `!settings` changes are lost, so module selection, access rights and
settings come from the template database and `SQLiteCustom.php`. Nothing that
must survive may exist only in a bot database: a running `!loot` list is lost on
a crash or reassignment, and the raidbot should say so when it joins.

### Scaling

- Keep each pool between its `MIN` and the length of its bot list, starting one
  bot at a time.
- Start another bot when load reaches `POOL_SCALE_UP_PERCENT` or a resource is
  uncovered. Do not start one for an organization larger than a single bot's
  capacity; it is reported instead.
- Stop only bots without assignments, after `POOL_IDLE_SECONDS`, without going
  below `MIN` or leaving the remaining bots at the scale-up load. Assigned
  resources are not rebalanced.

### BeBot requirements

On `aor-context`, `SQLitExpress.php` skips `StartBot.php` when
`BEBOT_PROVISION_ONLY` is set and exits nonzero on errors. `SQLiteCustom.php`
must apply the `BEBOT_COVERAGE_*` variables as shown in the tracked
`SQLiteCustom.php.dist`; a local copy without that block ignores the
controller's settings. The account password is still a command-line argument,
visible in the process list during provisioning.

## 8. Observability and failure policy

Report per-pool available capacity, pending resources, active assignments, stale
agents, last successful source update, and join/leave failures. Logs should
include correlation ID, resource key, generation, bot identity, transition, and
result, while excluding secrets and unnecessary player data.

Fail closed on invalid identities, stale revisions, unauthorized pools,
unknown channels, or malformed requests. Treat upstream state as unknown when
its freshness expires. Retry transient network failures with bounded
backoff; surface persistent errors and preserve the resource as uncovered rather
than inventing success.

## 9. Open decisions before implementation

1. Which engine/module owns authoritative organization online state and the
   relevant channels? Is there an existing event boundary suitable for reporting
   changes?
2. Which runtime object owns raid/team lifecycle, the stable raid key, and the
   raid channel identity?
3. Which APIs on the selected `aor-context` BeBot branch let a `Modules/Aor`
   cron callback inspect its active AO session and perform idempotent channel
   joins/leaves? What is the actual cron interval and acceptable coverage latency?
4. What are the approved service supervisor, local credential provisioning method,
   and durable controller-state mechanism for the same-host deployment?
5. What are the exact eligibility thresholds, grace periods, capacity units,
   rebalance policy, and behavior when a bot fails mid-assignment?
6. Which source snapshot/reconciliation method is available if the controller
   or engine is offline during a transition?

Resolve these against current code and the selected chatbot platform before
choosing project references, database changes, or a final wire contract.
