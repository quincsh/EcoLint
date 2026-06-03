<div align="center">

# 🌿 EcoLint 
**The Green Architecture Static Analyzer for .NET**

[![Build Status](https://img.shields.io/badge/build-passing-brightgreen)](#)
[![NuGet Version](https://img.shields.io/badge/nuget-v1.0.0--beta-blue)](#)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)
[![.NET Compatibility](https://img.shields.io/badge/.NET-8.0%20%7C%209.0%20%7C%2010.0-512BD4)](#)
[![DotNet Studios](https://img.shields.io/badge/DotNet%20Studios-Certified-success)](#)

</div>

---

## 🌍 The Eco-Computing Thesis (Why EcoLint?)

In the era of hyper-scale cloud computing, software efficiency is no longer just a performance metric—it is a critical environmental imperative. EcoLint is a specialized static code analyzer designed to detect **"Carbon Leaks"** in C# source code. These leaks are architectural anti-patterns that induce sustained Thermal Design Power (TDP) draw, memory-driven energy waves, and cloud infrastructure waste.

A minor runtime overhead—such as a redundant context switch, an unnecessary Garbage Collection (GC) sweep, or thread pool starvation—might seem negligible on a single developer's machine. However, when scaled across thousands of cloud containers or microservices in modern datacenters, these micro-inefficiencies compound into megawatts of wasted energy. EcoLint empowers developers to shift left on sustainability, neutralizing carbon-heavy code patterns before they ever reach the power grid.

---

## 🧮 Advanced Green Mathematics & Theoretical Ispaat

EcoLint evaluates architectural waste using rigorous engineering abstractions. Here are the formal models driving our analysis:

### Algorithmic Carbon Penalty ($C_{algo}$)

An $O(N^2)$ nested loop (Rule **ECO001**) escalates CPU core cycles exponentially compared to optimized $O(N)$ lookups. The thermal dissipation ($TDP_{watts}$) over execution time ($t$) can be modeled as:

$$ C_{algo} = \int_{0}^{t} \left( P_{base} + \alpha \cdot N^2 \cdot TDP_{watts} \right) dt $$

Where $\alpha$ represents the instruction set overhead factor. By refactoring to HashSets ($O(N)$), the penalty flattens out, drastically reducing the area under the power curve.

### Memory-Induced Gradients ($E_{GC}$)

Loop-based string concatenations (Rule **ECO002**) force frequent Ephemeral Garbage Collection (Gen 0/1) spikes. Allocating short-lived objects generates an energy tax ($P_{GC}$) that is directly proportional to the allocation rate ($R_{alloc}$):

$$ E_{GC} = \sum_{k=1}^{cycles} \left( \beta \cdot R_{alloc} \cdot \mu_k \right) $$

Where $\beta$ is the memory traversal energy constant and $\mu_k$ is the GC pause duration. Switching to `StringBuilder` near-zeroes $R_{alloc}$, flattening the energy gradient.

### Socket Exhaustion Grid Penalty ($S_{leak}$)

When `new HttpClient()` is instantiated directly in loops (Rule **ECO005**), it bypasses OS socket reuse, trapping thousands of TCP ports in `TIME_WAIT`. The infrastructure drain ($S_{leak}$) is modeled as:

$$ S_{leak} = \lim_{req \to \infty} \sum (Mem_{socket} \times t_{wait} \times req) $$

This rapidly degrades host density, forcing cloud orchestrators to spin up redundant VM instances to handle traffic, directly driving up datacenter cooling and power costs.

---

## 📋 Comprehensive Carbon Leaks Rules Catalog

EcoLint ships with a finely-tuned native engine comprising six core rules.

| Rule ID | Severity | Technical Anti-Pattern | Underlying Carbon Inefficiency | Green Architecture Mitigation |
| :--- | :--- | :--- | :--- | :--- |
| **ECO001** | High | Nested Loops over large datasets. | Exponential CPU core cycling ($O(N^2)$); sustained thermal output. | Optimize algorithms to linear time $O(N)$ using HashSets or Dictionaries. |
| **ECO002** | Medium | Dynamic String Concatenation (`+` or `+=`) inside loops. | Triggers aggressive Gen 0/1 GC sweeps; causes memory-induced energy spikes. | Switch to `StringBuilder` for loop-based string manipulations. |
| **ECO003** | High | Sync-over-Async via blocking calls (`.Result`, `.Wait()`). | Thread starvation; forces CPU cores to hang synchronously, idling while consuming power. | Refactor to use proper asynchronous `await` syntax to preserve thread pools. |
| **ECO004** | Medium | LINQ `.Count()` used purely for collection existence verification. | Forces full enumeration of collections, wasting CPU cycles on unnecessary counts. | Use `.Any()` which short-circuits upon finding the first element, saving cycles. |
| **ECO005** | High | Direct `new HttpClient()` instantiations inside loops or short-lived scopes. | Causes Socket Exhaustion (`TIME_WAIT` states); forces cloud orchestrators to scale up nodes. | Use `IHttpClientFactory` or a singleton `HttpClient` to multiplex OS sockets. |
| **ECO006** | Medium | Standard `foreach` over heavy collections where slices are sufficient. | Heap allocations overhead in high-frequency iteration blocks. | Utilize `Span<T>` / `ReadOnlySpan<T>` to achieve zero-allocation memory states. |

---

## ⚙️ Cluster Filtration & System Architecture

EcoLint utilizes a high-performance recursive AST-like execution model orchestrated by `AnalyzeProject` within `LintEngine.cs`. 

### Zero Internal False Positives

To ensure analytical integrity, EcoLint employs a deterministic cluster filtration system. Before a C# file is processed, its absolute path is split into sub-string tokens using `Path.DirectorySeparatorChar` (ensuring cross-platform parity across Windows, macOS, and Linux). 

The engine checks these tokens for absolute matches against structural directories. If a file resides inside `rules`, `engine`, `bin`, or `obj`, it is immediately bypassed (`continue`). This guarantees that EcoLint's internal regex definitions and engine logic are immune to self-flagging, making it entirely safe to run at the root of its own repository.

---

## 🚀 Installation & Full CLI Compendium

EcoLint requires the .NET SDK. It operates entirely as a standalone console pipeline.

### Build the Engine
To compile the engine with zero warnings and native optimization:
```bash
dotnet build --no-restore
```

### Run the Analyzer
To execute EcoLint and pipe target folders safely, use the double-dash argument separator:
```bash
dotnet run -- "C:\Users\User\Desktop\TargetProject"
```
*If no path is provided, EcoLint will scan its current execution directory.*

---

## 📊 Production JSON Report Schema

Upon execution, EcoLint aggregates findings and serializes them into a pristine JSON artifact (`ecolint-report.json`) at the execution root, engineered for CI/CD ingestion and telemetry dashboards.

### Valid JSON Sample Block

```json
[
  {
    "filePath": "C:\\Users\\User\\Desktop\\TargetProject\\Services\\DataAggregator.cs",
    "ruleId": "ECO001",
    "message": "Nested loop detected.",
    "suggestion": "Optimize the algorithm to linear time O(N) using HashSets or Dictionaries to reduce prolonged CPU TDP load.",
    "lineNumber": 142,
    "severity": "High"
  },
  {
    "filePath": "C:\\Users\\User\\Desktop\\TargetProject\\Clients\\ApiClient.cs",
    "ruleId": "ECO005",
    "message": "Direct HttpClient instantiation detected (Risk of socket exhaustion).",
    "suggestion": "Avoid creating 'new HttpClient()' instances directly inside loops or within 'using' blocks. This practice leads to socket exhaustion as sockets remain in TIME_WAIT status. Use 'IHttpClientFactory' or a singleton HttpClient instance to preserve server resources.",
    "lineNumber": 27,
    "severity": "High"
  }
]
```
*(Note: System-level properties like `ScanTimestamp` or `TotalIssuesFound` can be integrated into a wrapper object in future telemetry updates).*

---

## 🌱 Ecosystem & Eco-Studios Footer

<div align="center">
<b>EcoLint</b> is proudly maintained by <b>DotNet Studios</b>. <br>
<i>Preserving the power grid, one optimized thread at a time.</i>
</div>

### Contributing
We welcome green engineers! If you want to contribute new AST parsing rules for detecting carbon leaks, please submit a PR targeting the `Rules/` directory ensuring it implements `IEcoRule`.

### License
This project is licensed under the **MIT License**. See the `LICENSE` file for details.
