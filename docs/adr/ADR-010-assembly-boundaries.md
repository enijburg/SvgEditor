# ADR-010: Assembly boundaries and shared Copilot contracts

## Status
Implemented; validation pending.

## Context
The original Web assembly mixes the SVG domain, editing operations, browser
adapters and composition. The API and Web independently define Copilot messages;
the client's flattened command loses the server's strokeWidth property for arrows.

## Decision
Extract the SVG model, geometry helpers and bounded XML utilities into Core.
Extract state, history, commands, handlers, mediator abstractions/dispatch,
import/export and Copilot application into Application. Move the API's typed
Copilot DTOs to Contracts and use those same types for the client and command
application. Retain the existing public namespaces temporarily to limit churn
during the assembly migration. The browser remains the composition root and
discovers handlers in Application.

Enforce the complete declared production project graph with a mandatory
architecture validation phase and verify compiled assembly ownership and
dependency references with MSTest. Core, Contracts and Application have no
direct package or framework references. Add wire tests for all seven command
variants, required fields and unknown command rejection. Measure coverage of
Core, Application, Web and API separately in the existing test suites.

## Consequences
Core and Application can be loaded without a Blazor or ASP.NET host. The server
and client now consume one polymorphic protocol with the same JSON property names.
The current extraction does not make document mutations atomic, eliminate
existing internal cross-slice helper calls, or change the Copilot trust model.
Those are later workstreams. Existing public namespaces and the two test projects
remain temporarily for a smaller migration; assembly ownership is verified.
