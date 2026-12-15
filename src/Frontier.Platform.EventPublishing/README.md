# Frontier.Platform.EventPublishing

Derived outbound eventing (ADR-E17): turns recorded execution facts into canonical platform
events and publishes them to external subscribers.

**Events are derived, never raised.** A workflow progresses and records; this package reads what
was recorded and publishes events from it. It never takes part in orchestration, and a definition
never names it. The events are projections of recorded truth: they can be rebuilt and they are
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

Only the composition root should call this. It binds the `EventPublishing` section and validates
it at start, registers `IRecordedFactSink`, and registers the Event Grid adapter as
`IPlatformEventPublisher` **unless you registered your own first**.

```json
"EventPublishing": {
  "PublishWorkflowStatusEvents": true,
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
means some event was not published, and offering the batch again is what makes delivery
at-least-once. The partitions are `/engagementId`, so the change feed keeps each engagement's
facts in order.

`RecordedFact.FactId` must be stable across redeliveries, for example the snapshot id plus its
sequence. The event id is derived from it.

## The two event classes (ADR-E17 decision 3)

- **Workflow status**: a pass-through of the lifecycle vocabulary. An `execution_status` fact
  becomes `frontier.execution.{status}` (for example `frontier.execution.completed`), carrying
  the status and the provenance and nothing else. It is off unless `PublishWorkflowStatusEvents`
  is set. The `frontier.` prefix is reserved for this class.
- **Business events**: config entries `(workflowId, nodeId, fact) → event name + field
  projection`. A matching `node_fact` yields one event per entry. Its projected fields ride in
  `facts`, an inline ADR-E2 envelope under the entry's `SchemaRef`. If the recorded output is
  staged, its `PayloadRef` passes through as `payload_ref`.

## The contract (ADR-E17 decision 4)

`PlatformEvent` is a public contract on the canonical profile. It carries `schema_version` and
provenance back-references: execution, workflow, pinned definition version and hash, node, and
fact. These trace every event to the signed record. It carries **facts and refs, never content**,
and a ref grants nothing (ADR-SEC5). The consumer fetches content through the API under its own
authorization. Delivery is **at-least-once**, so consumers must be idempotent. `event_id` is
lowercase hex SHA-256 over the fact id and the event type, so a redelivered event repeats its id
exactly.

On Event Grid each event is a CloudEvents 1.0 envelope. Its `id` and `type` are the event's, its
`source` is `EventSource`, its `subject` is `engagements/{e}/executions/{x}[/nodes/{n}]`, its
`time` is the recorded time, and its `data` is the event's canonical bytes.

## Drift guards (normative)

1. **Mapping config is renames and field projections only.** Options validation enforces a
   grammar of names and dotted property paths. A condition, filter, index or expression cannot be
   written at all, so the mapping cannot become a second rules engine. Anything conditional
   belongs in the workflow (`DecisionNode`) or in the consumer.
2. **The publisher never dereferences.** A projection reads only what was recorded: the output's
   inline payload, or the facts beside its ref. `EventPublishing_ReferencesNoStorageSdk` holds
   this structurally, because the assembly references no storage SDK and so cannot fetch staged
   bytes.

## Back-pressure

There is no in-library buffer. A slow or failing publisher fails `AcceptAsync`, the feed is not
checkpointed, and the batch comes again. Retry and dead-lettering towards slow subscribers belong
to Event Grid, per subscription, behind the endpoint. (*Proposed, run 5: see DECISIONS.md, the
ADR-E17 build addendum.*)
