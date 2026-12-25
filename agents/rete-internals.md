# Rete internals: joins, subnets, aggregates

Context document for work on the performance of the NRules Rete implementation.
It describes how the engine works today, what each operation costs, and where the candidate optimizations are.

- Written against commit `5554d31c` (branch `develop`). No benchmark numbers are recorded here; section 11 lists how to take them.
- Paths are relative to `src/NRules/NRules/` unless they start with `bench/` or `src/`.
- Line numbers drift. Check a reference against the code before you rely on it, and fix the document when you find one that moved.
- Sections 1–8 describe what the code does. Section 9 is proposals. Section 10 lists suspicions that nobody has tested yet.

## 1. Vocabulary

| Term | Meaning here |
|---|---|
| Left / right | A binary beta node has a left input of tuples (`ITupleSource`) and a right input of facts (`IObjectSource`). |
| Left activation | A `Propagate*(context, List<Tuple>)` call on a beta node. |
| Right activation | A `Propagate*(context, List<Fact>)` call on a binary beta node. |
| Subnet | A branch of beta nodes whose result tuples are fed into the *right* input of another binary node through an `ObjectInputAdapter`. |
| Joined (correlated) subnet | A subnet that branches from the main chain's current beta memory, because its source imports earlier declarations. |
| Subnet join | A binary node whose right facts are `WrapperFact`s of a joined subnet. It matches a wrapper to a left tuple by tuple ancestry, not by a condition. |
| `L`, `R` | Number of tuples in the left memory and facts in the right memory of the node under discussion. |

## 2. Data structures

### Facts (`Rete/Fact.cs`)
- `Fact` (`:8`) wraps a user object. `Object` is virtual.
- `SyntheticFact` (`:40`) adds a settable `Source`. Used for aggregate results and linked facts.
- `WrapperFact` (`:46`) wraps a subnet `Tuple`. `Object`, `FactType` and `Source` forward to the wrapped tuple's `RightFact`. So only the *last* fact of a subnet tuple is visible downstream.

### Tuple (`Rete/Tuple.cs`)
- Immutable left-linked list: `LeftTuple`, `RightFact`, `Count`, `Id`, `Level` (`:25-38`). `Level` is the depth in the beta chain; the dummy tuple has level 0.
- `RightFact` is null for tuples produced by `NotNode` and `ExistsNode`. `Count` skips these; `Level` does not. The enumerator skips them (`:91-107`).
- `GroupId` (`:40`) is set to the parent tuple's `Id` by `BetaMemoryNode` when the child is created (`Rete/BetaMemoryNode.cs:36`, `:63`).
- `GetGroupId(level)` (`:42-47`) walks up the chain and returns the `Id` of the ancestor at `level`. It returns 0 when the tuple has no ancestor at that level. This is the whole subnet-join key.
- `Tuple` does not override `Equals`/`GetHashCode`. Every hash container keyed by a tuple uses the default object hash, although a unique `long Id` exists.
- Tuple ids come from a per-session counter (`IdGenerator.cs`).

### Batch containers
- `TupleFactList` (`Rete/TupleFactList.cs`): the (tuple, fact) pairs a beta node hands to its memory node. Runs of the same tuple are compressed.
- `TupleFactSet` (`Rete/TupleFactSet.cs`): one left tuple with the list of right facts to consider for it.
- `Aggregation` / `AggregateList` (`Rete/Aggregation.cs`): an ordered list of `TupleFactList`s, each tagged Added, Modified or Removed. A new list starts whenever the action changes (`:45-53`), so the order of transitions is preserved.

### Memories
- `AlphaMemory` (`Rete/AlphaMemory.cs:15`): `HashSet<Fact>`.
- `BetaMemory` (`Rete/BetaMemory.cs:17-18`): `HashSet<Tuple>` plus `Dictionary<(leftTuple, rightFact), childTuple>`. The dictionary answers "does this pair already have a child tuple" (`FindTuple` `:40`, `Contains` `:47`).
- There are no per-parent child lists and no indexes on join keys.

### Working memory (`WorkingMemory.cs`)
- Node memories are created lazily and found by dictionary lookup keyed by the node object, on every propagation call (`:126-144`).
- All per-tuple node state lives in one session-wide `Dictionary<TupleStateKey, object>` (`:38`, `:146-194`). The key is (node, tuple), hashed from two default object hashes (`:196-218`). Its users:

| Node | State per tuple |
|---|---|
| `NotNode`, `ExistsNode` | `Quantifier` (a boxed int counter), `Rete/TupleExtensions.cs:18-35` |
| `AggregateNode` | `FactAggregator` |
| `ObjectInputAdapter` | `WrapperFact` |
| `BindingNode` | `Fact` with the computed value |
| `RuleNode` | `Activation` |

## 3. Network construction

Files: `Rete/ReteBuilder.cs`, `Rete/ReteBuilderContext.cs`, `RuleNormalization.cs`, `RuleCompiler.cs`.

### General shape
- `RuleNormalization` runs first. It splits `Or` groups into separate `And` branches (one terminal and one `RuleNode` per branch, `ReteBuilder.cs:41-72`) and rewrites `ForAll` to `Not(And(base, Not(pattern + identity condition)…))`.
- The beta network is a left-deep chain in the order the rule was written. There is no join reordering.
- The chain starts at one shared `DummyNode`, which holds a single empty tuple per session (`Rete/DummyNode.cs:14-26`).
- `VisitAnd` (`:85-97`) builds a `JoinNode` for a pending alpha source before it visits the next child. So the first pattern is also joined (against the dummy tuple, with no conditions). Every fact of the first pattern gets its own `Tuple` and beta memory entry.
- Every beta node has exactly one `BetaMemoryNode` (`:367-378`). All results are memorized.
- The builder context tracks `BetaSource` (current beta memory), `AlphaSource` (pending right input) and `HasSubnet`. `ResetAlphaSource` clears the last two after each beta node (`ReteBuilderContext.cs:37-41`).

### Patterns without a source (`VisitPattern`, `:137-174`)
- `RootNode` → `TypeNode` → chain of `SelectionNode`s → `AlphaMemoryNode`.
- Condition split (`:147-162`): a condition with no imports, or one that imports only the pattern's own fact, goes to the alpha network. Any other condition goes to the beta list. After the first beta condition that depends on the fact, all later conditions also go to the beta list (`isPinned`), to keep the authored evaluation order (for example a null guard before a join condition).
- All beta conditions of one pattern sit in one `JoinNode`, as a list of separately compiled delegates.

### Node sharing
| Node | Shared when |
|---|---|
| `TypeNode` | same type (`:380-395`) |
| `SelectionNode` | same parent and equal expression (`:397-413`) |
| `AlphaMemoryNode` | one per alpha node (`:415-427`) |
| `JoinNode` | same left and right source, equal declarations and expressions (`:264-289`) |
| `NotNode`, `ExistsNode` | same left and right source (`:291-323`) |
| `AggregateNode` | same sources, name and expressions (`:325-347`) |
| `BindingNode` | same beta source and equal expression (`:349-365`) |
| `ObjectInputAdapter` | one per beta memory (`:250-262`) |

Expression equality is `Utilities/ExpressionElementComparer.cs`.

### Subnets
`Not`, `Exists` and `Aggregate` elements call `VisitSource` (`:220-233`). A pattern that has a source (the result of a query) calls `BuildSubnet` (`:235-248`). Both do the same thing:

1. If the source imports earlier declarations, copy the current context, so the subnet starts at the *current* beta memory (`new ReteBuilderContext(context)`). Otherwise start a fresh context at the dummy node.
2. Visit the source in that context.
3. If the subnet ended with a pending alpha source (a single pattern with alpha conditions only), use that alpha memory as the right input. No adapter is built and `HasSubnet` stays false.
4. Otherwise the subnet ended in a beta memory. Build an `ObjectInputAdapter` on it and set `HasSubnet = isJoined`.

`HasSubnet` becomes `isSubnetJoin` of the `JoinNode` (`:283`) or `AggregateNode` (`:340`) that consumes the subnet. `NotNode` and `ExistsNode` always pass `true` (`Rete/NotNode.cs:8`, `Rete/ExistsNode.cs:8`).

**Not, Exists and Aggregate nodes have no conditions of their own.** A correlated condition always lives in a `JoinNode` inside a subnet. All join results are materialized as tuples in the subnet's beta memory, each is wrapped in a `WrapperFact`, and the consuming node matches them back to its left tuples by ancestor id.

### Worked shapes
`α(T)` is the alpha memory of type `T` after its alpha conditions. `β` is a beta memory.

Plain join: `Match A; Match B(b.X == a.X)`
```
Dummy ─ Join(no cond) ─ β1 ─ Join(b.X == a.X) ─ β2 ─ Rule
          │                    │
        α(A)                 α(B)
```

Correlated negation: `Match A; Not<B>(b => b.X == a.X)`
```
Dummy ─ Join ─ β1 ─┬─ Join(b.X == a.X) ─ β2 ─ Adapter ─┐   (subnet)
         │         │    │                               │ right
       α(A)        │  α(B)                              │
                   └─ Not ──────────────────────────────┘ ─ β3 ─ Rule
```
β1's sinks are `[Join, Not]`, in this order. β2 holds one tuple per matching (a, b) pair.

Uncorrelated aggregate: `Match A; Query(q => q.Match<B>(alpha only).Collect())`
```
Dummy ─ Join ─ β1 ─ Aggregate(isSubnetJoin = false) ─ β2 ─ Rule
         │            │
       α(A)         α(B)
```
No adapter. Every tuple in β1 gets its own aggregator that holds all of α(B).

Correlated aggregate, the shape of `BenchmarkTwoFactAggregateRule`:
`Match A; Query(q => q.Match<B>().Where(b => f(b, a)).GroupBy(key))`
```
Dummy ─ Join ─ β1 ─┬─ Join(f(b, a)) ─ β2 ─ Adapter ─┐
         │         │    │                            │ right
       α(A)        │  α(B)                           │
                   └─ Aggregate(isSubnetJoin = true)─┘ ─ β3 ─ Rule
```

Query result with a later condition: a pattern with a source and conditions (`:180-186`) builds the subnet, then a `JoinNode` with those conditions over the subnet's output. Chained query operators nest: each operator's source is the previous operator's pattern.

## 4. Propagation semantics

Propagation is set-oriented. `ISession.InsertAll` sends one list of facts through the network, and nodes pass lists on.

### Ordering invariants
Any change must keep these. Subnet correctness depends on them.

1. **Assert: sinks first, memory second.** `AlphaMemoryNode.PropagateAssert` (`Rete/AlphaMemoryNode.cs:19-34`) and `BetaMemoryNode.PropagateAssertInternal` (`Rete/BetaMemoryNode.cs:105-120`) call all sinks and then add to their memory. A node that reads the opposite memory during an assert does not see the elements being asserted.
2. **Beta retract: memory first, sinks in reverse order** (`Rete/BetaMemoryNode.cs:133-148`). Alpha retract calls sinks first and then removes (`Rete/AlphaMemoryNode.cs:68-97`).
3. **A subnet's nodes attach to the shared beta memory before the node that consumes the subnet.** Together with 1 and 2 this gives:
   - New left tuple `t` asserted into β1: the subnet runs first and right-activates the consumer with the wrappers of `t`. `t` is not in β1 yet, so the consumer finds no left tuple and does nothing. Then the consumer is left-activated with `t` and reads the subnet memory, which is now filled.
   - Retract of `t`: the consumer is left-activated first, while the subnet memory still holds the wrappers. Then the subnet retracts, and the consumer's right activation finds nothing because `t` already left β1.
4. **Left updates through a subnet.** A subnet `JoinNode` ignores left updates (`Rete/JoinNode.cs:51`). A subnet `AggregateNode` ignores them for tuples that have subnet facts (`Rete/AggregateNode.cs:66-70`). The same update arrives from the right, through the subnet.
5. Activation order for rules of equal priority follows propagation order. A change that reorders outputs can change firing order and break tests that depend on it.

### `BetaMemoryNode` (`Rete/BetaMemoryNode.cs`)
- Assert (`:22-44`): one new `Tuple` per (tuple, fact) pair.
- Update (`:46-77`): `FindTuple` per pair. A found pair is an update, a missing pair becomes an assert.
- Retract (`:79-103`): `FindTuple` per pair. Missing pairs are dropped silently.

### `JoinNode` (`Rete/JoinNode.cs`)
| Input | Behavior |
|---|---|
| Left assert (`:29-47`) | For each new tuple, each candidate right fact: evaluate all conditions, pass matches. |
| Left update (`:49-74`) | Return at once for a subnet join. Otherwise for each pair: match → update; no match but a child exists → retract. |
| Left retract (`:76-95`) | For each pair: child exists → retract. No condition evaluation. |
| Right assert / update / retract (`:97-161`) | Same three rules, with all left tuples against the given facts. |

Conditions: `MatchesConditions` (`:163-184`) calls each delegate in turn and stops at the first false.

### `NotNode` and `ExistsNode` (`Rete/NotNode.cs`, `Rete/ExistsNode.cs`)
Each left tuple has a `Quantifier` that counts its right facts. Not passes a tuple while the count is 0, Exists while it is above 0.
- Left assert (`:12-33`): create the quantifier, set it to the number of facts in the tuple's set.
- Left update (`:35-53`): pass the update on when the tuple currently passes.
- Left retract (`:55-73`): remove the quantifier, retract when the tuple was passing.
- Right assert / retract (`:75-97`, `:104-126`): adjust the count of every left tuple by its number of facts, and assert or retract on a transition through 0.
- Right update: nothing.

### `ObjectInputAdapter` (`Rete/ObjectInputAdapter.cs`)
- Assert (`:21-39`): one `WrapperFact` per tuple, stored as tuple state.
- Update and retract (`:41-85`): look up the wrapper per tuple.
- `GetFacts` (`:87-97`): builds a new list from *all* tuples of the source memory, with one state lookup per tuple.

### `AggregateNode` (`Rete/AggregateNode.cs`)
Each left tuple has one `FactAggregator`.
| Input | Behavior |
|---|---|
| Left assert (`:33-52`) | Create the aggregator, add the tuple's facts (may be none). |
| Left update (`:54-87`) | Subnet join and the tuple has facts: skip. Otherwise `Modify` with all the tuple's facts, because selector expressions may depend on the tuple. No aggregator: create and add. |
| Left retract (`:89-108`) | Remove the aggregator, emit Removed for each of its aggregate facts. |
| Right assert (`:110-139`) | For each left tuple that has facts in this batch: add. No aggregator (it was reset after a handled error): create, re-add the full original set (`:126`), then add the batch. |
| Right update (`:141-170`) | `Modify`, or rebuild when there is no aggregator. |
| Right retract (`:172-195`) | `Remove`. |

`PropagateAggregation` (`:259-278`) sends each action run to the memory node as assert, update or retract.

### `BindingNode` (`Rete/BindingNode.cs`)
Evaluates one expression per tuple and stores the result `Fact` as tuple state. An update re-evaluates and always passes an update on (`:41-66`); there is no change detection.

### Alpha network
- `AlphaNode.PropagateAssert` (`Rete/AlphaNode.cs:19-41`) filters the batch into a new list and passes it to child nodes and the memory node.
- Update (`:43-62`): facts that still match go on as updates, facts that no longer match go on as retracts down the same branch. `AlphaMemoryNode` turns an update of an unknown fact into an assert (`Rete/AlphaMemoryNode.cs:36-66`).
- `RootNode` passes every fact to every `TypeNode`. Each checks `IsAssignableFrom` (`Rete/TypeNode.cs:13-17`).

### `RuleNode` (`Rete/RuleNode.cs:17-52`)
One `Activation` per tuple, stored as tuple state, added to, modified in or removed from the agenda.

## 5. Subnet join mechanics (`Rete/BinaryBetaNode.cs`)

All four binary nodes get their candidate pairs from three helpers.

| Helper | Used for | What it does |
|---|---|---|
| `JoinedSets(context, tuples)` `:42-56` | left activation | Copies the whole right memory (`GetFacts(...).ToList()`). Subnet join: `GroupFacts` over *all* right facts, then one dictionary lookup per tuple. Otherwise `CrossJoin`: every tuple shares the same full fact list. |
| `JoinedSets(context, facts)` `:58-72` | right activation | Copies the whole left memory (`GetTuples(...).ToList()`). Subnet join: `GroupFacts` over the incoming facts, then one set per left tuple. Otherwise `CrossJoin`. |
| `JoinedSet(context, tuple)` `:29-40` | aggregator rebuild | Same as the first, for one tuple. |

- `GroupFacts` (`:103-122`) returns an empty map unless the first fact is a `WrapperFact`. Otherwise it keys each wrapper by `WrappedTuple.GetGroupId(level)`, where `level` is the level of the left tuples (taken from `tuples[0]`). The cost per wrapper is the subnet depth.
- `JoinByGroupId` (`:74-91`) gives a tuple the facts filed under its `Id`. A tuple without facts gets a newly allocated empty list.
- When `GroupFacts` returns an empty map, the code falls through to `CrossJoin`. This is how Not and Exists over a plain alpha memory work although they always pass `isSubnetJoin = true`.

### Trace: correlated aggregate
Network: the correlated aggregate shape of section 3. β1 holds `M` tuples, α(B) holds `N` facts, β2 holds `S` join tuples.

Insert one `A` fact `a`:
1. First join, right assert: 1 dummy tuple. β1 creates tuple `t`.
2. β1 sink 1, subnet join, left assert: copy α(B) (`N`), evaluate `N` condition lists, `k` matches. β2 creates `k` tuples.
3. Adapter: `k` wrappers, `k` state entries.
4. Aggregate, right assert with `k` wrappers: copy β1 (`M` tuples, `t` not among them), group `k` facts, build `M` sets with `M` empty lists, skip all of them.
5. β2 adds its `k` tuples.
6. β1 sink 2, aggregate, left assert with `t`: adapter `GetFacts` does `S` state lookups into a new list, `ToList` copies it, `GroupFacts` builds a dictionary over all `S` wrappers, one lookup finds the `k` facts of `t`. Create the aggregator, add `k` facts.
7. β1 adds `t`.

Cost: `O(N)` for the join, which a nested-loop join cannot avoid, plus `O(M) + O(S)` of pure overhead in steps 4 and 6. `M` single inserts cost `O(M·S)` overall.

Insert one `B` fact `b`:
1. Subnet join, right assert: copy β1 (`M`), evaluate `M` condition lists, `m` matches. β2 creates `m` tuples, the adapter `m` wrappers.
2. Aggregate, right assert: copy β1 (`M`) again, group `m` facts, build `M` sets (`M − m` empty lists), state lookup and `Add` for `m` of them.

Each wrapper has exactly one matching left tuple, which is its ancestor at the left level. The node finds it by scanning the whole left memory.

## 6. Aggregation

- `FactAggregator` (`Rete/FactAggregator.cs`) wraps one `IAggregator` per left tuple. It maps each aggregate *object* to its `SyntheticFact` in an `OrderedDictionary` keyed with the fact identity comparer (`:19`), and turns `AggregationResult`s into entries of the `Aggregation` (`:47-67`).
  - Added: new `SyntheticFact` and a new `AggregateFactSource` (`:69-75`).
  - Modified: find the fact by the previous object, replace `RawObject` when the object changed (`:77-93`).
  - Removed: drop the map entry.
- `IAggregator` (`Aggregators/IAggregator.cs`): `Add`, `Modify`, `Remove` take the tuple and a batch of facts and return a collection of `AggregationResult`. This is a public extension point; custom aggregators implement it.
- Handled expression errors reset the aggregator: the state is dropped and all its aggregate facts are retracted (`Rete/AggregateNode.cs:253-257`). The next right activation rebuilds it from the full set.

Built-in aggregators (`Aggregators/`):
| Aggregator | State | Notes |
|---|---|---|
| `CollectionAggregator` | `FactCollection`: `Dictionary<IFact, NodePair>` and two linked lists | Emits one result per batch. Every batch after the first is Modified with the same collection object, so each batch updates everything downstream. |
| `SortedAggregator`, `MultiKeySortedAggregator` | `SortedDictionary` of linked lists and a fact → data map | Modify is remove and re-add. |
| `GroupByAggregator` | fact → key map, `DefaultKeyMap<TKey, FactGrouping>` | Allocates a key list and a result map per call. Compares keys with `object.Equals`. |
| `LookupAggregator` | fact → key map, `FactLookup` | One result per batch. |
| `ProjectionAggregator` | fact → value map | One result and one `Enumerable.Repeat` per fact. |
| `FlatteningAggregator` | fact → `OrderedHashSet`, reference counts per item | Modify rebuilds the fact's set. |

## 7. Expression evaluation

- `RuleExpressionCompiler.CompileLhsExpression` (`Utilities/RuleExpressionCompiler.cs:30-38`): a condition that imports only the current fact compiles to `Func<Fact, T>`, any other to `Func<Tuple, Fact, T>`.
- `ExpressionOptimizer` (`Utilities/ExpressionOptimizer.cs`) rewrites the user lambda into a block that unwraps its arguments. `UnwrapTuple` (`:79-111`) walks the tuple's linked list from the tail with a struct enumerator, down to the deepest position the expression needs, and assigns `Fact.Object` cast to the parameter type.
  - Cost per evaluation is proportional to the distance from the tail to the deepest fact used.
  - Each condition is its own delegate, so a join with three conditions walks the tuple up to three times per pair.
- `LhsExpression.Invoke` (`Rete/LhsExpression.cs:29-50`) wraps every call in try/catch/finally and checks `EventAggregator.TraceEnabled` in the finally block.
- Aggregate selectors are compiled as `ILhsExpression<object>` (`Utilities/RuleExpressionCompiler.cs:115-120`). A value-type key is boxed on return and unboxed by the aggregator's cast.
- The default compiler is `Expression.Compile()` (`Extensibility/ExpressionCompiler.cs`). `RuleCompiler.ExpressionCompiler` can replace it.

## 8. Cost model

`L` and `R` are the sizes of the opposite memories. `n` is the batch size. `d` is the subnet depth.

| Node, activation | Time | Allocation beyond results | Driver |
|---|---|---|---|
| Join, left assert or update | `O(R + n·R)` condition evaluations | copy of right memory, `n` sets | Nested loop. No index for equality conditions. |
| Join, right assert or update | `O(L + L·n)` condition evaluations | copy of left memory, `L` sets | Same. |
| Join, left or right retract | `O(n·R)` or `O(L·n)` dictionary lookups | copies as above | Scans the cross product with `memory.Contains` to find children. |
| Any subnet node, left activation | `O(S·d)` for `S` subnet tuples, for any `n` | list of `S` wrappers, copy of it, group dictionary and its lists | `GetFacts` and `GroupFacts` over the whole subnet memory per call. |
| Any subnet node, right activation | `O(L + n·d)` | copy of left memory, `L` sets, an empty list for each left tuple without facts | One set per left tuple, although each wrapper has one ancestor. |
| Not / Exists, right activation | above, plus `L` state lookups | above | `GetQuantifier` runs for every left tuple, also for those with zero facts in the batch. |
| Aggregate without subnet, left assert | `O(n·R)` aggregator adds | one aggregator with full state per left tuple | An uncorrelated aggregate is duplicated per left tuple: `O(L·R)` memory. It costs nothing extra only when the aggregate is first in the rule (the left side is the dummy tuple). |
| Aggregate without subnet, left update | `O(n·R)` selector evaluations | | `Modify` with all facts for each updated tuple. |
| Correlated Not / Exists / Aggregate | join cost plus subnet cost | per match: a `Tuple`, two memory entries, a `WrapperFact`, a state entry | The join results are materialized only to be counted or aggregated. |
| Alpha, per batch and node | `O(n)` | one or two lists per node | |
| Root → type nodes | `O(n · number of type nodes)` | | Linear `IsAssignableFrom` scan, no cache per runtime type. |
| Every node, every propagation | one dictionary lookup, two `Environment.TickCount` | | `PerfCounter` (`Diagnostics/PerfCounter.cs`) always collects metrics through `MetricsAggregator.GetMetrics`. Per call, not per fact. |
| Tuple state get / set / remove | one dictionary operation in a session-wide map | | Default object hashing of node and tuple; virtual `Equals`. The map grows with every tuple in every stateful node. |
| Node memory lookup | one dictionary lookup per propagation | | Keyed by node object. |

Memory per beta match: a `Tuple` object, one `HashSet` entry and one dictionary entry in the beta memory.

Batching hides part of this. With one `InsertAll` per fact type, each `O(L)` or `O(S)` overhead is paid once per batch. With single-fact inserts or forward chaining it is paid per fact. The `InsertIncremental` benchmark methods measure the second case.

## 9. Candidate optimizations

Ranked by expected gain against risk. None is implemented. Each needs a benchmark before and after.

1. **Subnet right activation: go to the ancestor directly.**
   Walk `WrappedTuple.LeftTuple` up to the left level and get the left `Tuple` object itself. Group the batch by that tuple. This removes the copy of the left memory, the `L` sets and the empty lists.
   - Files: `Rete/BinaryBetaNode.cs`, the four binary nodes, perhaps `Rete/Tuple.cs`.
   - Risk: the ancestor is not in the left memory yet when the activation comes from a new left tuple (invariant 3). A membership test is needed; `IBetaMemory` has none for a plain tuple today. Output order changes from left-memory order to fact order (invariant 5).
   - Guards: `AggregateSubnetTest`, `SubnetUpdateTest`, `ForAllWithBetaConditionTest`, the `*Not*` and `*Exists*` fixtures.

2. **Subnet left activation: keep an index from ancestor id to wrappers.**
   Maintain it in the adapter on assert and retract instead of rebuilding it per call. A left activation becomes a lookup per tuple.
   - Files: `Rete/ObjectInputAdapter.cs`, `Rete/BinaryBetaNode.cs`, `WorkingMemory.cs` for per-session storage.
   - Risk: one adapter can feed several consumers, and their left levels can differ in principle. Check before fixing the index on one level. The index must follow invariant 1 (visible to left activations only after the subnet memory holds the tuples).

3. **Remove the `ToList()` copies of the opposite memory.**
   Iterate the memory directly, and return early when the batch is empty.
   - Files: `Rete/BinaryBetaNode.cs:32,46,60`, `Rete/ObjectInputAdapter.cs:87-97`.
   - Risk: the copy protects against the memory changing during iteration. With invariant 1 the opposite memory should not change inside one node's activation, but re-entrant propagation through shared nodes must be checked.

4. **Hash-indexed joins for equality conditions.**
   Detect `left-expression == right-expression` conditions at build time, keep hash indexes on both memories, and probe instead of scanning.
   - Files: `Rete/ReteBuilder.cs` (condition analysis), `Rete/JoinNode.cs`, memories, `Utilities/RuleExpressionCompiler.cs`.
   - Largest gain for plain joins, and the largest change. Open points: key extraction must keep the authored evaluation order and the error events of `LhsExpression`; indexes must be maintained on update when a key changes; node sharing must include the index definition; equality semantics (`==` against `Equals`, nulls) must match the compiled expression.

5. **Child lists for retract.**
   Give a tuple (and a fact, per node) a list of its child tuples, as in Doorenbos' Rete. A retract walks the children and no longer probes the cross product.
   - Files: `Rete/Tuple.cs`, `Rete/BetaMemory.cs`, `Rete/JoinNode.cs`.
   - Cost: more memory per tuple, and list maintenance on every assert.

6. **Conditions inside Not, Exists and Aggregate nodes.**
   For a single correlated pattern, evaluate the beta conditions in the node and skip the subnet: no join tuples, wrappers or state entries.
   - Files: `Rete/ReteBuilder.cs` (`VisitSource`, `VisitPattern`), the three nodes.
   - Risk: this changes the network topology and the node-sharing rules. Right updates of Not and Exists would need real handling, because a fact's match status can change. The diagnostics schema (`Diagnostics/SchemaReteVisitor.cs`) changes shape.

7. **State storage per node.**
   Replace the session-wide (node, tuple) dictionary with an array indexed by node id that holds a dictionary keyed by tuple, or with state slots on the tuple. Same for node memories (array by node id). Give `Tuple` a hash code from `Id`.
   - Files: `WorkingMemory.cs`, `Rete/Tuple.cs`.
   - Low risk, mechanical. Helps every stateful node.

8. **Type dispatch cache.**
   Cache the list of matching `TypeNode`s per runtime type in `RootNode`.
   - Files: `Rete/RootNode.cs`, `Rete/AlphaNode.cs`, `Rete/TypeNode.cs`.
   - Matters for rule sets with many fact types. The cache belongs to the shared network, so it must be thread-safe across sessions.

9. **Smaller items.**
   - Compile all conditions of a join into one delegate that unwraps the tuple once. Error and trace events are reported per expression today, so this needs care.
   - Make metrics collection optional or cache `NodeMetrics` per node.
   - Remove boxing in `DefaultKeyMap` (`Equals(key, _defaultKey)`) and in the key comparisons of `GroupByAggregator` and `LookupAggregator`; reuse the per-call lists.
   - Share one aggregator across left tuples for an uncorrelated aggregate whose expressions do not import earlier declarations.
   - Pre-size the result lists in alpha nodes, or pass the input list through when all facts match.

## 10. Open questions (unverified)

These come from reading the code. No test was written or run for them.

1. **Not / Exists over an uncorrelated subnet that produces wrapper facts.** These nodes always join by group id. If the subnet starts at the dummy node and the left tuples are at level 1 or deeper, `GroupFacts` files the wrappers under ids that belong to the subnet's own chain (or under 0). The map is not empty, so there is no fall-through to `CrossJoin`, and each left tuple appears to get zero facts. Write a test with a `Not` or `Exists` over an uncorrelated multi-pattern or aggregate source placed after a first `Match`.
2. **`VisitSource` with an uncorrelated `And` group.** `VisitAnd` leaves the last child's alpha source pending. `BuildTerminal` joins it for the top level, but `VisitSource` takes a pending alpha source as the whole subnet result (`Rete/ReteBuilder.cs:227-232`). The earlier patterns of the group look dropped. Check whether the DSL or the JSON rule model can produce this shape.
3. **Adapters shared by consumers at different left levels** (see optimization 2).
4. Whether any caller depends on `JoinedSets` returning a snapshot (see optimization 3).

## 11. Measuring

### Benchmarks
Project: `bench/NRules.Benchmark/NRules.Benchmark` (BenchmarkDotNet, `net10.0`). Usage, profiles, result files and the comparison script are described in `bench/README.md`.

```bash
./build.sh Build Benchmark
dotnet build/bin/NRules.Benchmark/net10.0/NRules.Benchmark.dll --anyCategories Meta --label "<what changed>"
bench/analysis/.venv/bin/python bench/analysis/analyze.py
```

- `./build.sh Build Benchmark` builds NRules and the benchmarks in Release with the release version number, and copies the binaries to `build/bin/NRules.Benchmark/net10.0`. Run the benchmarks from there, not from the project's `bin` folder.

- The default `quick` profile runs in-process with few short iterations. It is for finding changes, not for proving them: confirm a flagged case with a second run or with `--profile full`.
- Each run goes to `bench/results/<UTC timestamp>_<commit>[-dirty]/` (not tracked in git). Commit and rebuild before a run you want to keep: the run records the commit the binaries were built from and warns when it differs from the checkout.
- Two-fact benchmarks take a `Size` parameter `<fact1 count>x<fact2 count>`: `100x100`, `1000x1000`, `1000x10`.

| Benchmark (`Meta/`) | Covers |
|---|---|
| `BenchmarkOneFactRule` | alpha network, agenda |
| `BenchmarkMultipleRules` | many rules on one fact type |
| `BenchmarkManyFactTypes` | routing of facts to type nodes, 10 and 100 types |
| `BenchmarkTwoFactJoinRule` | plain join on `b.Int % 2 == a.Int % 4` (low selectivity) |
| `BenchmarkTwoFactKeyJoinRule` | join on a key, each fact matches two others |
| `BenchmarkThreeFactJoinRule` | chain of two key joins |
| `BenchmarkTwoFactNotRule`, `BenchmarkTwoFactExistsRule` | correlated quantifier (join in a subnet) |
| `BenchmarkTwoFactUncorrelatedNotRule` | quantifier over a plain alpha memory |
| `BenchmarkTwoFactAggregateRule` | correlated aggregate (subnet join and `GroupBy`) |
| `BenchmarkTwoFactCollectRule` | uncorrelated `Collect` behind a match (one aggregate per left tuple) |
| `BenchmarkForwardChainingRule` | facts inserted by rule actions, one at a time |

Most of them have the methods `Insert` (one batch per type), `InsertIncremental` (facts inserted one at a time, alternating between types), `InsertUpdate` and `InsertRetract`. `InsertIncremental` is the one that shows the per-activation overheads of section 8.

`Micro/Expressions/*` and `Micro/Equality/*` (category `Micro`) measure compiled expression invocation and equality comparers.

Not covered yet: update or retract of single facts in a large session, queries chained after an aggregate, `Or` groups, and bindings.

### Per-node metrics
- `ISession.Metrics` (`IMetricsProvider`, `Diagnostics/MetricsAggregator.cs`) gives input and output counts, durations and element counts per node id, for insert, update and retract. Durations use `Environment.TickCount`, so the resolution is milliseconds.
- The network structure with node ids comes from `ISessionSchemaProvider.GetSchema()` (`Diagnostics/SchemaReteVisitor.cs`), and as DGML from `Diagnostics/Dgml/DgmlWriter.cs`. See `docs/articles/diagnostics.md`.

### Tests that guard the semantics
```bash
dotnet test src/NRules/Tests/NRules.IntegrationTests
dotnet test src/NRules/Tests/NRules.Tests
```
- Subnets: `AggregateSubnetTest`, `SubnetUpdateTest`, `FromQuery*Test`, `MultipleQueriesSingleJoinRuleTest`, `GroupJoinSeveralQueriesTest`, `JoinFollowedByGroupByOnDifferentKeyTest`.
- Quantifiers: `*Not*RuleTest`, `*Exists*RuleTest`, `TwoFactOneForAllCheckRuleTest`, `ForAllWithBetaConditionTest`.
- Aggregates: `*GroupBy*Test`, `*Collection*Test`, `*Select*Test`, `*Flatten*Test`, `AggregateEvaluationExceptionTest`.
- Sharing and ordering: `NodeSharingTest`, `NodeSharingNonEquivalentExpressionsTest`, `CoJoined*Test`, `AlphaConditionAfterBetaConditionTest`, `PriorityTest`.
- Unit level: `src/NRules/Tests/NRules.Tests/Rete`, `src/NRules/Tests/NRules.Tests/Aggregators`.
