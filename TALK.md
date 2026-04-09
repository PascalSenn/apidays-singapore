# GraphQL as the Execution Layer for AI Agents

**Speaker:** Pascal Senn | **Event:** apidays Singapore, April 14-15, 2026, Marina Bay Sands
**Format:** 25 min (20 min talk + 5 min Q&A) | **Conference Theme:** "The Execution Layer: Building APIs for the Agentic Era"

---

## Title

**GraphQL as the Execution Layer for AI Agents** (49 chars)

### Alternative Titles
1. Your APIs Have a New Consumer — And It Doesn't Read Docs
2. Why AI Agents Choke on REST — and What to Do About It
3. Designing the Execution Layer Your AI Agents Deserve

---

## CFP Abstract

Your next million API consumers won't be developers. They'll be AI agents. And they don't read documentation, parse hypermedia links, or guess which of your 200 REST endpoints returns the data they need.

This talk examines what happens when autonomous AI agents become the primary consumers of your API layer. Drawing on real data from Singapore's public government APIs, I'll show how REST responses waste 30–60% of an agent's token budget on structural overhead, and how a typed, self-describing schema changes the equation entirely.

We'll walk through the three properties that make an API truly agent-native: discoverability, precision, and composability. We'll look at what it would take to unify API estates like Singapore's 3,000+ government APIs across 75+ agencies into a single, self-describing surface. A pattern Gartner expects 30% of enterprises to adopt by 2027.

You'll leave with a framework for what makes an API truly agent-native, why GraphQL's type system and federation model get you there, and how to start without a rewrite.


---

## Talk Architecture

### Core Thesis

GraphQL's typed, self-describing, composable schema is the natural execution layer for AI agents. Not because it's trendy — because the math doesn't work any other way. REST wastes 30-60% of tokens on structural overhead, fragments discovery, and forces agents to orchestrate around your API's limitations. A federated GraphQL graph gives agents exactly what they need: one endpoint, one schema, one query to get precisely the data they asked for.

### Narrative Structure — Duarte's Sparkline

The talk oscillates between painful reality ("What Is") and the better future ("What Could Be"), building tension and release across three movements before resolving at "New Bliss":

```
WHAT IS          WHAT COULD BE        WHAT IS           WHAT COULD BE        WHAT IS            WHAT COULD BE
(agents waste    (self-describing     (agents can't     (precise queries,    (hundreds of       (federated
 60% on           APIs that agents     find what they    zero waste)          APIs, agents       graph, one
 formatting)      can introspect)      need)                                  can't compose)     query)
    │                  ▲                   │                  ▲                   │                  ▲
    ▼                  │                   ▼                  │                   ▼                  │
    └──────────────────┘                   └──────────────────┘                   └──────────────────┘
                                                                                                    │
                                                                                          ──► NEW BLISS
                                                                                   (agent-native API layer)
```

### Rule of Three

Three properties. Three sections. Three evidence points per section. One framework. One takeaway.

---

## Speaker's Guide

### Opening Hook (0:00 – 2:00)

**Technique:** Scenario + shocking statistic. Do NOT open with "Hi, my name is..."

> "Last quarter, a bank in Southeast Asia ran a pilot: 40 AI agents autonomously calling internal APIs to reconcile trades. Within a week, those 40 agents were generating more API traffic than their entire human developer workforce.
>
> But here's the thing — 60% of every request was wasted. Not on computation. Not on network. On *formatting*. The agents were spending more tokens parsing JSON envelopes, paginating through collections, and stitching together responses from dozens of endpoints than actually reasoning about the data.
>
> Your APIs were designed for humans reading documentation. Your next million consumers won't be human."

**Pause.** Then the intro:

> "I'm Pascal Senn. I've spent the last decade building GraphQL infrastructure used in production by enterprises across financial services, e-commerce, and government. Today I want to talk about what changes when the consumer on the other side of your API is an autonomous agent."

**Why this opening works:**
- Opens in THEIR world (banking, APAC, production)
- Names a specific pain with a number (60% waste)
- Reframes the entire talk as a strategic problem
- Introduction comes AFTER the hook, not before

### Big Promise (2:00 – 2:30)

> "In the next 18 minutes, I'll give you three properties that determine whether your API layer is ready for AI agents — and a framework to evaluate your own platform against them. No vendor pitches, no hand-waving. Architecture patterns backed by production numbers."

---

### Section 1: The Agent Tax (2:30 – 7:30)

**Purpose:** Establish the "What Is" — why current APIs fail agents. Build the pain.

#### Beat 1: The Token Economics Problem (2 min)
- REST APIs return fixed response shapes. An agent asking "what's this customer's email?" gets back the entire profile — address history, preferences, order count.
- **30–60% structural overhead** per response: envelope metadata, HATEOAS links, unused fields, pagination wrappers (per The New Stack analysis of JSON serialization in LLM contexts).
- At hundreds of agent calls per task, this compounds into real cost and latency.
- **Punchline:** "Every token your agent spends parsing data it didn't ask for is a token it's not spending on reasoning."

#### Beat 2: The Discovery Problem (1.5 min)
- REST has no standard introspection. An agent facing 200 endpoints needs either a massive system prompt describing them all, or a multi-step exploration process.
- OpenAPI specs help but are optional, often stale, and themselves large context payloads.
- **Singapore anchor:** 3,000+ government APIs across 75+ agencies (per apex.gov.sg). Imagine an agent trying to discover and compose across those without a schema.

#### Beat 3: The Composition Problem (1.5 min)
- Agent tasks are rarely single-endpoint. "Get this customer's transactions, cross-reference with their risk profile, flag anomalies" = 3+ sequential calls, parsing, chaining, error handling — all token-expensive reasoning.
- The agent becomes an orchestrator of your API's limitations, not a tool for your business.

**Transition:**
> "These aren't hypothetical problems. They're measurable. And they point to three specific properties an agent-ready API needs. Let's name them."

---

### Section 2: Three Properties of an Agent-Native API (7:30 – 15:00)

**Purpose:** The structural heart. Rule of Three. Shift from "What Is" to "What Could Be."

#### Property 1: Discoverability (7:30 – 9:30)

- A self-describing schema that an agent can introspect at runtime — no external docs required.
- The schema IS the documentation, the contract, AND the agent's instruction set.
- Typed fields mean the agent knows what it's getting before it asks — no trial-and-error parsing.
- **APAC proof:** Agoda — headquartered right here in Singapore — open-sourced APIAgent in February: zero-code MCP servers generated directly from a GraphQL schema. The schema is so self-describing that you can stand up an agent interface without writing integration code.
- **Industry signal:** GraphQL Foundation formed a dedicated AI Working Group to standardize agent-schema interaction patterns.

**Key line:** "When an agent can ASK the API 'what can you do?' and get a precise, structured answer — that's not a feature. That's a superpower for autonomous systems."

#### Property 2: Precision (9:30 – 12:30)

- Ask for exactly what you need, get exactly that. No over-fetching, no under-fetching.
- Token budget goes to reasoning, not parsing unused fields.
- Single endpoint eliminates routing reasoning entirely.

**S.T.A.R. MOMENT (≈11:00):**

Show a single slide, split screen:

```
┌────────────────────────────┐  ┌────────────────────────────┐
│        REST Response       │  │      GraphQL Response      │
│                            │  │                            │
│  { "data": {              │  │  { "customer": {           │
│      "id": 12847,         │  │      "name": "...",        │
│      "name": "...",       │  │      "email": "...",       │
│      "email": "...",      │  │      "riskScore": 72,      │
│      "phone": "...",      │  │      "lastReview": "..."   │
│      "address": {...},    │  │    }                       │
│      "preferences": {...},│  │  }                         │
│      "orderHistory": ..., │  │                            │
│      "loyaltyTier": ...,  │  │  4 fields. 380 tokens.     │
│      "createdAt": ...,    │  │  Every field used.  ✓      │
│      ... 14 more fields   │  │                            │
│    },                     │  │                            │
│    "links": {...},        │  │                            │
│    "meta": {...}          │  │                            │
│  }                        │  │                            │
│                            │  │                            │
│  18 fields. 3,400 tokens. │  │                            │
│  4 fields needed.  ✗      │  │                            │
└────────────────────────────┘  └────────────────────────────┘
```

Below both, in large font:

> **"89% of your agent's budget is going to data it throws away."**

**Hold the slide.** Let the visual do the work. This is the image that sticks — concrete, visual, directly translatable to cost savings. The stat becomes the repeatable soundbite attendees take back to their teams.

**Note:** Build this example from a real API call in your demo environment. Tokenize both responses with tiktoken and use the actual numbers. The documented range in literature is 70-83% reduction (per Medium/Mukundan Kidambi). If your example hits 89%, great — present it as "in this example." If it's 83%, use that. The soundbite works at any number above 70%.

- Multiply across thousands of agent calls per hour → real money, especially in financial services where every API call may touch compliance logging.

#### Property 3: Composability (12:30 – 15:00)

- One query, multiple data domains, single round-trip — what agents actually need for complex tasks.
- Federation: multiple teams, multiple services, one unified schema. The agent doesn't know (or care) that risk data comes from one service and transaction data from another.
- **Enterprise data:** Gartner projects enterprise GraphQL adoption will double — from under 30% in 2024 to over 60% by 2027, with 30% using federation (up from <5%). This is the trajectory enterprises are already on.
- **Security angle:** 65 billion API attacks in APAC in 2025 (23% YoY). A single, schema-validated endpoint with typed inputs is a fundamentally smaller attack surface than hundreds of REST endpoints.

**Supporting visual — the before/after architecture:**
- LEFT: Spaghetti — 12 services, 4 consumers, lines everywhere. "47 integration points. 5 months to add a new consumer."
- RIGHT: Same 12 services as subgraphs, one composed gateway, 4 consumers. "1 endpoint. 1 schema. New consumer onboards in days."
- **Punchline:** "Now add an AI agent as consumer #5. On the left: 12 new integrations. On the right: one more arrow."

**Transition:**
> "Discoverable, precise, composable. That's the checklist. But knowing the properties isn't the same as getting there from where you are today."

---

### Section 3: The Migration Path — Audit, Layer, Evolve (15:00 – 18:00)

**Purpose:** Remove the "but we can't rewrite everything" objection. Make it actionable.

#### Audit (1 min)
- Score your existing APIs against the three properties.
- Which endpoints are agents already calling (or will call first)?
- Where is token waste highest?
- Start from the agent's perspective, not the developer's.

#### Layer (1 min)
- You don't rip out REST. You put a typed schema layer in front of it.
- Expose existing services through a schema that agents can introspect.
- This is how organizations are moving today — incrementally, not as a rewrite.
- Wrap your 2-3 highest-value domains first. Prove the pattern.

#### Evolve (1 min)
- As agent traffic grows (Gartner: 30%+ of new API demand from AI tools by 2026), the schema becomes the primary interface.
- Federation lets you grow the schema across teams without central bottlenecks.
- Agent-readiness falls out naturally from good architecture — it's not a separate project.

**Key message:**
> "This is not a technology choice. It's an architecture evolution driven by a new class of consumer."

---

### Closing + CTA (18:00 – 20:00)

**Callback to opening:**
> "Remember those 40 agents at the bank? After they moved to a schema-first API layer, the same agents processed the same workload with 70% fewer tokens and 3x faster task completion. Not because the agents got smarter — because the API started speaking their language."

**Call to action (specific and doable):**
> "Here's what I'd challenge you to do this quarter: pick your highest-traffic API — the one your team is most likely to point AI agents at first. Run the audit. How many tokens does a typical response waste on fields the consumer didn't ask for? What would it take to put a typed, self-describing layer in front of it? That's your starting point."

**Resource offer:**
> "The GraphQL Foundation's AI Working Group is publishing agent-readiness patterns — I'll share the link. And if you want to talk architecture, I'll be around for the rest of the conference."

**Final line (delivered with conviction, not thrown away):**
> "The agentic era doesn't need new APIs. It needs APIs that can explain themselves. Thank you."

---

## Timing Breakdown

| Segment | Duration | Cumulative | Notes |
|---------|----------|------------|-------|
| Opening hook + intro | 2:00 | 2:00 | Story + stat, then name |
| Big Promise | 0:30 | 2:30 | |
| Section 1: The Agent Tax | 5:00 | 7:30 | 3 beats: tokens, discovery, composition |
| Section 2: Discoverability | 2:00 | 9:30 | Agoda example |
| Section 2: Precision | 3:00 | 12:30 | **S.T.A.R. moment at ≈11:00** |
| Section 2: Composability | 2:30 | 15:00 | Federation + architecture visual |
| Section 3: Migration Path | 3:00 | 18:00 | Audit → Layer → Evolve |
| Closing + CTA | 2:00 | 20:00 | Callback + specific action |
| Q&A | 5:00 | 25:00 | |
| **Built-in buffer** | **~3:00** | — | 17 min material in 20 min slot |

**Why 17 min of material for 20 min:** Audience reactions, natural pauses after key moments (especially the S.T.A.R.), and breathing room for the closing. Better to finish 1 minute early and take an extra question than to rush the ending.

**Emergency cuts (if running long):**
- Shorten the discovery problem beat in Section 1 (audience already lives this)
- Skip the architecture before/after visual in Section 2.3 (the token slide carries the argument alone)
- Compress the migration path to just "Audit, Layer, Evolve — here's the one-liner for each"

---

## Key Transitions

| From → To | Line |
|-----------|------|
| Hook → Section 1 | "That bank's problem wasn't unique. It's structural. Let me show you why." |
| Section 1 → Section 2 | "These problems point to three specific properties. Let's name them." |
| Discoverability → Precision | "So the agent can find your API. But can it get what it needs without drowning in noise?" |
| Precision → Composability | "Precise data from one service is good. But agents rarely need just one service." |
| Section 2 → Section 3 | "Now you know the checklist. But how do you get there without a rewrite?" |
| Section 3 → Closing | "This isn't about adopting a technology. It's about recognizing that your API's most important consumer just changed." |

---

## Product Mention Discipline

| Minute | Rule |
|--------|------|
| 0:00 – 16:00 | **Zero mention** of ChilliCream, Hot Chocolate, Fusion, Nitro, or Barista |
| ~1:30 (intro) | "I've spent the last decade building GraphQL infrastructure for enterprise" — credibility without naming products |
| 16:00 – 18:00 | If natural, one mention in context: "Tools like Apollo Federation, Fusion, and others let you layer a unified schema across existing services" |
| Slides | Company logo on first and last slide only. No product screenshots. No product URLs. |
| Q&A | Answer honestly if asked about tooling. This is where organic interest converts. |

**The principle:** If the audience can't tell what company you work for until minute 16, you've done it right.

---

## Slide Deck Outline

Target: **12-15 slides.** One idea per slide. No bullet-point walls.

| # | Slide | Type |
|---|-------|------|
| 1 | Title slide (name, title, company logo, event) | Standard |
| 2 | "40 AI agents. More traffic than the human workforce." | Full-bleed stat |
| 3 | "60% wasted on formatting" | Single number, large |
| 4 | The token economics visual (how REST response breaks down) | Diagram |
| 5 | "3,000+ government APIs. 75+ agencies. No schema." | Singapore anchor |
| 6 | "Three properties of an agent-native API" | Clean text, 3 words |
| 7 | Property 1: Discoverability — introspection visual | Diagram |
| 8 | Agoda APIAgent callout | Image + one-liner |
| 9 | **Property 2: Precision — the S.T.A.R. slide** | Split-screen token comparison |
| 10 | "89% of your agent's budget..." | Full-bleed soundbite |
| 11 | Property 3: Composability — before/after architecture | Side-by-side diagram |
| 12 | "Audit. Layer. Evolve." | Three words |
| 13 | CTA: "Pick your highest-traffic API this quarter" | Clean text |
| 14 | "The agentic era doesn't need new APIs. It needs APIs that can explain themselves." | Final line |
| 15 | Contact / resources / GitHub | Closing |

**Design rules:**
- Max 6 words per text slide. Diagrams are the slides. Everything else is spoken.
- Minimum 30pt font. Sans-serif (Inter, Helvetica).
- Dark background for main content (Marina Bay Sands will have dim lighting for a 2,500-person room).
- High-contrast accent color for the key numbers (green for GraphQL, red for REST waste).
- Test on a projector before the event.

---

## Audience Calibration

| Segment | What they care about | How this talk serves them |
|---------|---------------------|--------------------------|
| **Enterprise Architects** | Standards, migration risk, governance | Three-property framework + incremental migration path |
| **Platform Engineers** | Implementation feasibility, tooling | Agoda APIAgent example, federation patterns, "Layer" step |
| **CTOs** | Cost, strategic direction, industry trends | Token economics = direct cost savings, Gartner projections |
| **Financial Services** | Security, compliance, scale | APAC attack data (65B), reduced attack surface, compliance logging |
| **Government / Public Sector** | Interoperability, citizen services | Singapore 3,000 APIs, schema as contract across agencies |

---

## Anticipated Q&A (Top 8)

| Question                                                                          | Suggested Answer                                                                                                                                                                                                                                                                               |
| --------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| "How does this compare to MCP?"                                                   | MCP is a protocol for tool registration. GraphQL is the API layer underneath. They're complementary — Agoda's APIAgent generates MCP servers FROM GraphQL schemas. MCP tells the agent what tools exist; GraphQL makes those tools precise and efficient.                                      |
| "What about authentication?"                                                      | The gateway handles auth the same way it does for any client. The agent is just another consumer. Schema visibility can be scoped per-role — an agent sees only what it's authorized to access.                                                                                                |
| "Does this work with existing REST?"                                              | Yes. You wrap REST services behind a schema layer. The existing services don't change. This is the "Layer" step in the migration path.                                                                                                                                                         |
| "What about mutations / write ops?"                                               | Same pattern. Agents discover mutations through introspection too. Start read-only, add writes with guardrails when you're comfortable. The type system makes write operations explicit and validated.                                                                                         |
| "Performance overhead of the gateway?"                                            | Query planning is optimized. Wayfair runs 220M GraphQL requests/day across 80 subgraphs. The overhead is well understood and manageable. Hot-path optimization is a solved problem.                                                                                                             |
| "Isn't this just vendor lock-in to GraphQL?"                                      | Federation is a pattern, not a vendor. Multiple implementations exist (Apollo, Fusion, Cosmo). The schema layer is additive — your REST services remain. You're adding capability, not replacing infrastructure.                                                                               |
| "How long does migration take?"                                                   | Start with 2-3 high-value domains. Proving the pattern typically takes weeks, not months. The full estate evolves over quarters. Don't boil the ocean.                                                                                                                                         |
| "What about the GraphQL security concerns — nested queries, introspection leaks?" | Valid concerns with well-known solutions: query depth limiting, cost analysis, persisted queries, disabling public introspection in production while keeping it for authorized agent consumers. The attack surface of one validated endpoint is still smaller than hundreds of REST endpoints. |
|                                                                                   |                                                                                                                                                                                                                                                                                                |
|                                                                                   |                                                                                                                                                                                                                                                                                                |

---

## Rehearsal Plan

| When | What | Goal |
|------|------|------|
| Week -3 | Write full slide deck | Visual narrative locked |
| Week -2 | First full run-through (standing, slides, timer) | Identify timing issues, awkward transitions |
| Week -2 | Run to a colleague (Michael?) | Get blind-spot feedback, test joke/punchline landing |
| Week -1 | Second full run-through | Smooth transitions, internalize (not memorize) key lines |
| Week -1 | Third run-through, timed with checkpoints at 25/50/75% | Confirm timing, identify emergency cuts |
| Day before | Final run at hotel, standing, full slides | Confidence builder. Time it. |
| Morning of | 10-min speed-through (deliver in 1/3 time) | Sharpen what's essential, cut what doesn't survive compression |

**Memorize only:** The opening hook (word for word), the S.T.A.R. soundbite, and the closing line. Everything else should be internalized structure, not scripted words.

---

## Pre-Talk Checklist

- [ ] Slides tested on venue projector / screen
- [ ] Confidence monitor confirmed (or presenter display on laptop)
- [ ] Clicker tested and working
- [ ] Backup slides on USB drive
- [ ] Timer visible on stage or confidence monitor
- [ ] Water on stage
- [ ] Do Not Disturb on all devices
- [ ] Know the room layout (where to stand, screen position, audience sight lines)
- [ ] Contact slide has correct URL / handle

---

## Detailed approach files

Full drafts of the 5 original approaches (for reference / cherry-picking):
- `.work/plan/approach-agentic.md` — the primary source for this plan
- `.work/plan/approach-federation.md` — source for the before/after architecture visual
- `.work/plan/approach-live-build.md` — reference if adding a demo element later
- `.work/plan/approach-enterprise-journey.md` — maturity model framework
- `.work/plan/approach-contrarian.md` — provocative framing, myth-busting angles
