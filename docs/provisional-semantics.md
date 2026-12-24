# Provisional semantics

What Rede.Net does where Rede.Language's Execution Semantics (`docs/language/semantics.md`) leave a question open. **None of this is a language rule, and programs must not rely on it.** Each entry is a question for Rede.Language, and changes here when it is answered.

| Open question | What Rede.Net does |
|---|---|
| **Order** of several `when initialized` operations, and of the operations one evaluation selects (S-ORD-1 is a template) | Performs them in the module's order. |
| **Ordering references** (`before`, `after`), which the bytecode can carry | Ignores them, with a warning at load. |
| **`when initialized` operations with parameters** (S-INIT-1) | Refuses the module. `rede-lang` 0.1.0 and `redec` 0.1.0 accept such a program, so this shows only when it is run. |
| **Which operations one evaluation selects** when an operation has several parameters (S-EVAL-1) | Selects only operations with exactly one parameter, of the evaluated context's type, and no qualifications. |
| **Termination** of evaluations that keep causing each other | Fails when evaluations nest more than 1000 deep (`--max-depth`), naming the innermost evaluations. |
| **Failure** of a binding (no S-ERR rule yet) | Stops the run. Nothing else occurs, and the error names the binding, the operation and the `evaluate` that led to it. |
| **What a binding may do to Rede state** | Nothing. |
| **Concurrency** | None: one operation at a time, waiting for asynchronous bindings. |
