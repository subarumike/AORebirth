# Organization and Raid Chatbot Control Plane

Status: design proposal only. No controller, bot-agent protocol, project, endpoint,
credential, schema, or runtime integration is implemented by this document.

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

Initial policy candidates, requiring owner confirmation before implementation:

- Organization: eligible when the authoritative online-member count is at least
  one; release when it reaches zero, optionally after a short grace period to
  avoid churn during reconnects.
- Raid: eligible when the raid exists and has at least two members in its team;
  define whether dropping below two is immediate release or subject to a grace
  period. The stable raid ID and exact channel identity must come from the raid
  owner.

Keep the org and raid pools strictly separate. A bot advertises availability
and a capacity in units meaningful to its actual workload. Choose the eligible
bot minimizing normalized load (assigned load divided by capacity), excluding
unhealthy or at-capacity bots. Define deterministic tie-breaking and avoid
rebalance churn: do not move a healthy assignment merely because another bot's
load changes slightly. Initially, one resource may count as one unit; measure
before modeling more elaborate weights.

Define explicit behavior for no available capacity: leave the resource pending,
report it as uncovered, and retry when capacity returns. Do not falsely report
coverage. Bot removal, maintenance, pool changes, and forced reassignment should
be explicit operations with auditable outcomes.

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
