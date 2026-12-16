# Frontier.Platform.EventPublishing

Derived outbound eventing (ADR-E17): turns recorded execution and registry facts into canonical
platform events and publishes them to external subscribers.

**Events are derived, never raised.** A workflow progresses and records; this package reads what
was recorded and publishes events from it. It never takes part in orchestration, and a definition
never names it (the reference allow-list in `EventPublishingDriftGuardTests` admits no DurableTask
or engine-tier assembly). The events are projections of recorded truth: they can be rebuilt and they are
never authoritative. Adding a consumer or a channel never touches a definition. **It is optional
to deploy**: a host that does not call `AddFrontierEventPublishing` runs the bare platform with no
outbound events.

## Install

```bash
dotnet add package Frontier.Platform.EventPublishing
```

Requires a GitHub Packages source with a `read:packages` token — see the
[repository README](https://github.com/markchivs73/frontier-platform).

## Use

```csharp
services.AddFrontierEventPublishing(configuration);
```

Only the composition root should call this (a convention of the consuming solution: this repo has
no composition root to hold it to). It binds the `EventPublishing` section and validates
it at start, registers `IRecordedFactSink`, and registers the Event Grid adapter as
`IPlatformEventPublisher` **unless you registered your own first**. You must also register an
`IRecordedFactDeadLetter` (see below): there is no default, and the sink does not resolve without one.

```json
"EventPublishing": {
  "PublishWorkflowStatusEvents": true,
  "PublishRegistryLifecycleEvents": true,
  "EventGridTopicEndpoint": "https://<topic>.<region>-1.eventgrid.azure.net/api/events",
  "EventSource": "/frontier/<deployment>",
  "BusinessEvents": [
    {
      "WorkflowId": "supplier-onboarding",
      "NodeId": "validate-upload",
      "Fact": "completed",
      "EventName": "supplier.upload.validated",
      "SchemaRef": "events/supplier-upload-validated/1.0",
      "Fields": { "rows": "row_count", "rejected_count": "rejected.count" }
    }
  ]
}
```

The topic is reached with `DefaultAzureCredential` (ADR-SEC3). Configuration holds a location,
never an access key; give the host identity the *EventGrid Data Sender* role on the topic.

## The seam you supply: the change-feed reader

Recorded truth (snapshots, lifecycle documents) lives in containers the consuming solution owns,
in shapes this package does not know. So the consumer hosts the change-feed reader, in the worker
head or as a side-car. It maps each document to `RecordedFact` values and hands each batch to
`IRecordedFactSink.AcceptAsync`. **Checkpoint the feed only after that call returns.** A throw
means some event was not published (or a malformed fact was not reported), and offering the batch
again is what makes delivery at-least-once. The package cannot enforce this, because it never sees the reader or its lease:
the rule rests on the consumer's reader. The partitions are `/engagementId`, so the change feed keeps each engagement's
facts in order. That ordering statement applies to execution facts only: registry facts come from your registry
record feed and carry no engagement ordering guarantee from this library, so subscribers key on `event_id` and order
by `record_id`/`record_version`/`occurred_at_utc`.

**A malformed fact does not stall the feed.** A `RecordedFact` that breaks its kind's rules (a
missing id, a non-UTC time, a status fact without a status, a registry fact carrying an execution
reference, and so on) is a defect in your document mapping, which no retry can cure. The sink
skips it, logs it at Warning with its fact id and violations, and hands it with those violations to
your `IRecordedFactDeadLetter`; the rest of the batch is published. Where it goes from there (a
dead-letter container, an alert) is yours. If the dead-letter port or the publisher throws, the sink
throws and the batch comes again, so a transient fault is never mistaken for a malformed fact.

```csharp
services.AddSingleton<IRecordedFactDeadLetter, MyDeadLetterContainer>();
```

`RecordedFact.FactId` must be stable across redeliveries, for example the snapshot id plus its
sequence. The event id is derived from it. This too rests on the consumer's mapping; the package
only sees one delivery at a time, so it cannot tell a redelivery with a new id from a new fact.

## The event classes (ADR-E17 decisions 3 and 4)

- **Workflow status**: a pass-through of the lifecycle vocabulary. An `execution_status` fact
  becomes `frontier.execution.{status}` (for example `frontier.execution.completed`), carrying
  the status and the provenance and nothing else. It is off unless `PublishWorkflowStatusEvents`
  is set. The `frontier.` prefix is reserved for the platform's pass-through classes.
- **Business events**: config entries `(workflowId, nodeId, fact) → event name + field
  projection`. A matching `node_fact` yields one event per entry. Its projected fields ride in
  `facts`, an inline ADR-E2 envelope under the entry's `SchemaRef`. Each field copies **one scalar
value** (string, number, boolean or null); a path that ends on an object or array is left out, so
a mapping can never copy a recorded subtree into an event. If the recorded output is
  staged, its `PayloadRef` passes through as `payload_ref`.
- **Registry lifecycle**: a pass-through of the registry vocabulary (connector or agent
  `registered`/`active`/`retired`, per ADR-CD9/ADR-E13a). A `registry_lifecycle` fact becomes
  `frontier.registry.{transition}`, carrying as provenance the record id and version, the
  transition and the acting human (the ADR-E8 actor string the registry recorded), and **no
  execution or engagement reference**: a registry record belongs to the deployment. Its time is
  the event's `occurred_at_utc`. It is off unless `PublishRegistryLifecycleEvents` is set.

## The contract (ADR-E17 decision 4)

`PlatformEvent` is a public contract on the canonical profile. It carries `schema_version` and
provenance back-references: execution, workflow, pinned definition version and hash, node, and
fact for an execution event; record id and version, transition, actor, and fact for a registry
event. These trace every event to the signed record. It carries **facts and refs, never content**,
and a ref grants nothing (ADR-SEC5). In code that means: staged bytes are never fetched (drift
guard 2), and a projection copies only named scalar values, never a recorded object or array
(`FactProjectionTests.Project_InlinePayloadSubtree_IsNotCopiedIntoTheEvent`). Which scalars are
named is the mapping author's choice, reviewed like any other configuration. The consumer fetches content through the API under its own
authorization. Delivery is **at-least-once**, so consumers must be idempotent. `event_id` is
lowercase hex SHA-256 over the fact id and the event type, so a redelivered event repeats its id
exactly.

On Event Grid each event is a CloudEvents 1.0 envelope. Its `id` and `type` are the event's, its
`source` is `EventSource`, its `subject` is `engagements/{e}/executions/{x}[/nodes/{n}]` (or
`registry/{record id}/versions/{version}` for a registry event), its
`time` is the recorded time, and its `data` is the event's canonical bytes.

## Drift guards (normative)

1. **Mapping config is renames and field projections only.** Options validation enforces a
   grammar of names and dotted property paths. A condition, filter, index or expression cannot be
   written at all, so the mapping cannot become a second rules engine. Anything conditional
   belongs in the workflow (`DecisionNode`) or in the consumer.
2. **The publisher never dereferences.** A projection reads only what was recorded: the output's
   inline payload, or the facts beside its ref. `EventPublishingDriftGuardTests` holds this
   structurally: the assembly's references are an allow-list (no storage SDK, no `System.Net.*`,
   no DurableTask), no type of its own names an HTTP or socket type, and only the Event Grid
   adapter names an Azure type.

## Back-pressure

There is no in-library buffer. A slow or failing publisher fails `AcceptAsync`, the feed is not
checkpointed, and the batch comes again. Retry and dead-lettering towards slow subscribers belong
to Event Grid, per subscription, behind the endpoint: that is the topic's subscription
configuration, which no code in this package touches or can test. (Decided 2026-12-16: see
ADR-PA56 in DECISIONS.md.)
