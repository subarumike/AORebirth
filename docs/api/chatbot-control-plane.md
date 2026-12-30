# Organization and Raid Chatbot Control Plane

Status: early, non-integrated preparation. `Tools/ChatbotControl` contains an
in-memory allocation planner and a read-only WorldEngine status console command,
not an active controller. The BeBot `aor-context` checkout contains an inactive
context-state helper. No bot, channel, credential, or assignment integration is
in place. No real bot test or deployment has been performed. The supplied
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

The engines own their existing runtime facts and report relevant state changes.
The controller owns bot availability, pool membership, assignment, leases,
reconciliation, and command delivery. Bot-specific integration owns the
connection to the chatbot platform and the actual AO channel join/leave actions.

The controller can run on the same host as the engines initially, but it remains
an independently configured and restartable process. Engine producers reach its
state-ingress interface over the internal server network. Remote BeBot instances
initiate authenticated HTTPS requests to the controller through an explicitly
approved route (for example, a restricted public endpoint or VPN); no inbound
listener needs to be opened on each bot host. Hosting location and service
manager are deployment choices, not product/runtime semantics.

### Repository placement

No chatbot controller implementation was found in the current repository. The
existing PORK work is a separate read-only exporter under `Tools/PorkForAor`; it
is not an appropriate owner for command delivery or bot allocation.

The public `bitnykk/BeBot` repository's `aor-context` branch was inspected at
`606b729adafe4679a0ff6d7d874f9559099cd9fd`. It contains `Modules/Aor/AorOrg.php`
and `AorRaid.php`, both `BaseActiveModule` implementations with a one-minute
cron callback. Each unregisters that callback after its first run and, using
preconfigured bot fields, sends an AO group-join packet through the existing
`$this->bot->aoc` connection. The org module uses configured guild identity; the
raid module uses configured raid identity. These are currently one-shot,
per-bot join helpers, not a central-pool agent: no controller registration,
heartbeat, capacity report, task polling, dynamic reassignment, leave operation,
or controller acknowledgement is present in these modules. Their log records
the local `send_packet` result; it does not report a separate controller-level
confirmation of observed channel membership.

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

Given this evidence, the initial agent still belongs in the external PHP BeBot
`Modules/Aor` integration and should reuse the existing AO connection. Both
periodic HTTPS polling and a persistent controller socket are viable. The
persistent-socket option is now supported by a demonstrated BeBot production
pattern, not merely a theoretical option; polling may still be preferable if its
freshness is enough and minimizing connection resources is the priority. The
current AOR cron is one-minute and one-shot, so recurring polling would require
changing its scheduling/lifecycle. A companion process is not indicated unless
the module APIs prove insufficient.

If the controller is later implemented in this repository, a small standalone
project under `Tools/ChatbotControl/` is a candidate location, with its own
`Program.cs` entrypoint and service configuration. This is a proposed location,
not an existing path or approved project. Keep its wire contract documented
here. Do not put the controller inside BeBot or an AO engine, and do not add a
separate agent process unless BeBot's supported module interfaces prove
insufficient.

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

The controller is the single coordinator for its configured pools. It:

- accepts authenticated, versioned state updates from trusted producers;
- computes whether each organization or raid is eligible for coverage;
- allocates eligible resources to healthy bots in the matching pool;
- sends desired-state assignments and tracks acknowledgements;
- detects stale agents, retries safely, expires leases, and reconciles state;
- exposes restricted health and operational status without exposing AO or bot
  credentials.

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
chat APIs cannot reliably perform the required operations. Do not create a
second, generic "auth service" for the agent initially: authentication is part
of the controller's agent protocol. The current AOR module hooks and join-packet path are identified above; the
controller transport, repeat scheduling, channel leave/reconciliation behavior,
and reliable server-observed join confirmation remain unimplemented and require
focused verification against the selected AOR branch before implementation.


## 4. Communication model

Use distinct authenticated interfaces for producers and agents:

1. **Producer to controller:** an internal HTTPS API carrying organization or
   raid state updates. Events should include a stable resource key, source,
   monotonically increasing revision (or equivalent ordering token), observed
   time, and the complete relevant desired state. Complete snapshots make
   duplicate delivery and recovery easier than relying on one-shot edge events.
2. **BeBot agent to controller:** an authenticated HTTPS interface supports
   either periodic request/response polling or a persistent authenticated
   connection. With polling, scheduled module callbacks can send heartbeat,
   declared pool/capacity, and last acknowledged assignment revision, receive
   pending desired-state updates, and acknowledge observed join/leave outcomes.
   Polling cadence sets the upper bound on command pickup latency and should be
   chosen from the coverage-response requirement and BeBot's actual cron cadence.
   The inspected AOR modules register a one-minute callback but unregister it
   after one invocation; recurring polling therefore needs an explicit recurring
   schedule or timer, not just reuse of the current one-shot callback. This is
   the lower-complexity, lower-connection-overhead starting option when that
   freshness is sufficient. If the required response time, delivery quality,
   or measured polling cost favors it, a persistent TLS connection (for example,
   WebSocket or a suitable framed TCP protocol) can provide prompt
   server-to-agent updates and heartbeat/liveness on the existing BeBot process.
   BeBot's IRC module demonstrates a module-owned socket and cron-driven receive/
   reconnect pattern, but does not establish support for this controller's
   protocol or TLS/WebSocket stack. Its reconnect, timeout, and resource costs
   must be measured; it is a valid alternative, not prohibited by the PHP-module
   design.
3. **Operations:** a restricted health/status surface may be provided separately.
   Do not expose administrative reassignment or credential operations on a
   public unauthenticated route.

The engine interface remains internal. Remote BeBot agents need an approved
network path to the agent interface, but they do not need access to the engine
ingress or operational administration. The controller API is not an arbitrary
public API: all routes require service identity and authorization, and network
reachability must be explicitly restricted. Select polling or persistent
connections against an explicit freshness target, actual BeBot lifecycle, and
measured resource use rather than assuming either is universally preferable.

### Authentication and authorization

- Give every producer and agent a distinct identity and revocable credential.
- Prefer mutual TLS where the deployment can provision and rotate certificates;
  otherwise use short-lived, rotatable tokens over TLS with a documented
  enrollment and revocation process.
- Scope an agent identity to one bot and its declared pool. Scope producer
  identities to the state types they may publish. Authenticate before accepting
  state or commands.
- Never use an in-game `/tell` as authentication or as the control protocol.
  A simulated tell relies on game presence and character permissions, does not
  provide reliable delivery/acknowledgement semantics, and couples remote
  operations to an owner/admin character.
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
- Raid: eligible with at least two human members. Its load is one raid per bot;
  raid capacity is configured independently of organization capacity. The stable
  raid identity and exact channel remain to be established from the runtime.
- Both types retain the assignment for a configurable grace period after they
  become ineligible; the initial default is 60 seconds. Eligibility returning
  during grace cancels release. Unknown or absent source data must not start or
  advance the grace period.

The preparatory in-memory planner permits multiple resources per bot and picks
an available matching-pool bot with sufficient remaining capacity using the
lowest post-assignment load/capacity ratio and a deterministic identity
tie-break. An existing organization that grows above capacity stays assigned;
no additional resources go to that bot until it has capacity again. A resource
that cannot fit remains unassigned; automatic overload and rebalancing are not
implemented. The last nonzero load stays reserved through grace and release.
A release needs explicit confirmation before its capacity is reused. An unavailable
bot keeps its existing assignments: failover needs an authoritative session
fence and must not infer that a timeout means the old bot left.

This planner is not a service, persistent store, message transport, or channel
integration. Its generations are process-local and do not fence stale work
across restarts. Callers must serialize access and provide authoritative data.
The BeBot context helper is not wired into message dispatch, security or the
existing raid module. Real multi-organization/raid isolation, consent, routing,
server-confirmed joins/leaves, restart recovery, and failure handling remain
blocking integration work before a real shared-bot trial.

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

The `org-watch` command reads the grouped count through the character DAO. It is
a local development diagnostic restricted to loopback `cellao_codex_clean` or
`aorebirth_new`; the owner explicitly authorized read-only access to the latter.
Use a database account with SELECT-only permissions. Configure it in the launching
process, without committing credentials:

```powershell
$env:CHATBOT_CONTROL_DB = '<local read-only MySQL connection string>'
$env:CHATBOT_CONTROL_BOT_IDS = '<comma-separated bot character IDs, or none>'
$env:CHATBOT_CONTROL_ORG_INTERVAL_SECONDS = '60'
dotnet run --project Tools\ChatbotControl\ChatbotControl.csproj -- org-watch
```

The interval is optional (1 to 86400 seconds, default 60). The bot ID setting is
required: `none` is an explicit declaration that there are no bots to exclude.
The operator must provide the complete bot identity set. Reconciliation prints a
baseline and subsequent count changes, and discards the baseline on a database
error. The online flag may be stale during engine recovery and is not proof of a
human session. The owner confirmed periodic monitoring against the local database;
query cost under representative load remains unmeasured. No assignments or
channel operations are performed.

The intended monitor will also react to post-commit presence or organization
membership changes and coalesce bursts. This event transport, trusted dynamic
bot identity source, recovery handling and planner integration are not implemented;
currently `org-watch` only polls. The existing private BotService handles scoped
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
every 5 seconds); event delivery, remote agents, durable state and per-resource
module state (`!loot`, `!online`) are not implemented.

Controller: set the `org-watch` variables plus `CHATBOT_CONTROL_TOKEN` (16+
characters), then run `ChatbotControl bot-control`. Optional:
`CHATBOT_CONTROL_PORT` (7610), `CHATBOT_CONTROL_GRACE_SECONDS` (60).

Capacity counts online members for an orgbot and raids for a raidbot. An org or
raid left uncovered for 15 seconds is reported once as a console `WARNING`.

BeBot (`Modules/Aor/AorCoverage.php`): use a bot character without its own org,
and set `AOR_COVERAGE_URL=http://localhost:7610`, `AOR_COVERAGE_TOKEN` and
optionally `AOR_COVERAGE_CAPACITY` (20) in the process environment. The module
is inactive without them. The pool follows `$guildbot`; configured `$guild_id`
and `$raid_id` are ignored, and org roster updates are disabled.

For a message on a covered channel the sender temporarily has MEMBER (org),
GUEST (raid) or LEADER (current World raid leader) access. Nothing is stored,
bans still apply and tells are unaffected.

Wire format: `POST /sync` with a bearer token,
`{"bot","pool","capacity","joined":[ids]}` returning
`{"channels":[ids],"leaders":{"raidId":characterId}}`.
"Joined" means the chat server announced the channel to the bot. A release is
confirmed when the bot stops reporting it after sending the leave. A bot silent
for 20 seconds is dropped and its resources reassigned; the bot leaves its
channels after 15 seconds without a controller. ChatEngine treats a bot's
organization or raid channel data set with mute flags as a leave.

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
4. What is the approved hosting location, internal engine route, remote-agent
   network path, service supervisor, credential provisioning method, and durable
   controller-state mechanism?
5. What are the exact eligibility thresholds, grace periods, capacity units,
   rebalance policy, and behavior when a bot fails mid-assignment?
6. Which source snapshot/reconciliation method is available if the controller
   or engine is offline during a transition?

Resolve these against current code and the selected chatbot platform before
choosing project references, database changes, or a final wire contract.
