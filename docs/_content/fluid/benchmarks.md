---
title: Benchmarks
description: "How Fluid compares with other .NET template engines, and with compiled templates."
---

A benchmark application is provided in the source code to compare Fluid, [Scriban](https://github.com/scriban/scriban), [DotLiquid](https://github.com/dotliquid/dotliquid), [Liquid.NET](https://github.com/mikebridge/Liquid.NET), and [Handlebars.NET](https://github.com/Handlebars-Net/Handlebars.Net).
Run it locally to analyze the time it takes to execute specific templates.

TL;DR — Fluid is faster and allocates less memory than all other well-known .NET Liquid parsers.

## Comparison with other .NET engines

**Parse: Parses a simple HTML template containing filters and properties**

Scriban takes 64% longer to parse and allocates almost 4 times as much memory as Fluid.

![Parse benchmark comparison](/fluid/assets/benchmarks/benchmark-parse.svg)

**ParseBig: Parses a Blog Post template**

Scriban takes 2.2 times as long to parse and allocates over 5 times as much memory as Fluid.

![Large template parse benchmark comparison](/fluid/assets/benchmarks/benchmark-parse-big.svg)

**Render: Renders a simple HTML template containing filters and properties, with 100 elements**

DotLiquid takes over 12 times as long to render and allocates 18 times as much memory as Fluid.
The second best, Handlebars (Mustache), takes 59% longer and allocates over 3 times as much memory.

![Render benchmark comparison](/fluid/assets/benchmarks/benchmark-render.svg)

Tested on 12/25/2026 with
- Parlot 2.5.1
- Scriban 7.6.1
- DotLiquid 2.3.260
- Handlebars.Net 2.5.0

- Liquid.NET 0.10.0 (Ignored since much slower and not in active development for a long time)

<details>

<summary>Benchmark.NET data</summary>

``` text
BenchmarkDotNet v0.16.0-preview.2, macOS 27.3.1 (26C91) [Darwin 27.3.0]
Apple M4 Pro, 1 CPU, 14 logical and 14 physical cores
Memory: 48 GB Total, 25.95 GB Available
.NET SDK 11.0.100
  [Host]   : .NET 11.0.0 (11.0.0, 11.0.26.53018), Arm64 RyuJIT armv8.0-a
  ShortRun : .NET 11.0.0 (11.0.0, 11.0.26.53018), Arm64 RyuJIT armv8.0-a

Job=ShortRun  IterationCount=3  LaunchCount=1
WarmupCount=3

| Method              | Mean       | Error      | StdDev    | Ratio  | RatioSD | Gen0    | Gen1    | Allocated | Alloc Ratio |
|-------------------- |-----------:|-----------:|----------:|-------:|--------:|--------:|--------:|----------:|------------:|
| Fluid_Parse         |   1.551 us |  0.2163 us | 0.0119 us |   1.00 |    0.00 |  0.3090 |       - |   2.54 KB |        1.00 |
| Scriban_Parse       |   2.549 us |  0.3042 us | 0.0167 us |   1.64 |    0.01 |  1.2245 |  0.0648 |  10.01 KB |        3.94 |
| DotLiquid_Parse     |   4.075 us |  0.1225 us | 0.0067 us |   2.63 |    0.02 |  1.9608 |  0.0229 |  16.05 KB |        6.32 |
| Handlebars_Parse    | 425.752 us | 29.5414 us | 1.6193 us | 274.49 |    2.02 | 16.1133 |  7.8125 | 135.51 KB |       53.37 |
|                     |            |            |           |        |         |         |         |           |             |
| Fluid_ParseBig      |   6.364 us |  0.2188 us | 0.0120 us |   1.00 |    0.00 |  1.1444 |  0.0153 |   9.37 KB |        1.00 |
| Scriban_ParseBig    |  14.115 us |  1.7888 us | 0.0981 us |   2.22 |    0.01 |  5.8746 |  1.1749 |  48.07 KB |        5.13 |
| DotLiquid_ParseBig  |  19.975 us |  0.8006 us | 0.0439 us |   3.14 |    0.01 | 11.4136 |  0.5188 |  93.46 KB |        9.98 |
| Handlebars_ParseBig | 293.667 us | 27.9881 us | 1.5341 us |  46.15 |    0.22 | 17.5781 |  8.7891 | 146.19 KB |       15.61 |
|                     |            |            |           |        |         |         |         |           |             |
| Fluid_Render        |  13.803 us |  0.1847 us | 0.0101 us |   1.00 |    0.00 |  4.4403 |       - |  36.31 KB |        1.00 |
| Scriban_Render      |  66.559 us |  7.0809 us | 0.3881 us |   4.82 |    0.02 | 17.0898 |  2.5635 | 140.76 KB |        3.88 |
| DotLiquid_Render    | 170.225 us |  9.5711 us | 0.5246 us |  12.33 |    0.03 | 80.0781 | 15.1367 | 655.62 KB |       18.06 |
| Handlebars_Render   |  21.996 us |  0.9468 us | 0.0519 us |   1.59 |    0.00 | 14.5874 |       - | 119.31 KB |        3.29 |
```

</details>

## Compiled templates and static engines

Some engines compile templates into the application instead of reading them at runtime. This benchmark compares Fluid's [compiled templates](guide/template-generator.md), [RazorSlices](https://github.com/DamianEdwards/RazorSlices) and [Lissic](https://github.com/gendeg/Lissic) with Fluid rendering a parsed template, and with the same page written by hand in C#. Each one renders the product template with 100 products and HTML-encodes the values. Compiled Fluid templates read the products with [source-generated accessors](guide/model-accessor-generator.md), parsed ones with the default accessors.

**Render: renders the product template to a string**

Compiled Fluid templates are the fastest engine: they take 36% less time than parsed ones and allocate the same memory. RazorSlices takes 24% less time than parsed Fluid templates and allocates 51% more, and Lissic takes 23% less time and allocates 2.3 times as much. Hand-written C# takes 68% less time, for reference.

![Compiled templates and static engines render benchmark comparison](/fluid/assets/benchmarks/benchmark-static-render.svg)

**Render to UTF-8: renders the product template as UTF-8 to a buffer, like an HTTP response body**

Compiled Fluid templates take 34% less time than parsed ones. RazorSlices takes 49% less time than parsed Fluid templates and allocates 70% less. Lissic takes 24% less time and allocates 3.5 times as much when each render copies the products into the template classes it generates. When the same model is built once and reused, it is the fastest engine, taking 66% less time and allocating nothing.

![Compiled templates and static engines UTF-8 render benchmark comparison](/fluid/assets/benchmarks/benchmark-static-render-utf8.svg)

These engines are faster because the compiler reads the template, not the application. In exchange, the template has to be part of the application's source code: changing it means rebuilding and redeploying, and it can't be provided by users, stored in a database or edited after deployment. Fluid can do both: compile the templates that ship with the application, and parse the others, with the same syntax and the same output. Each engine also has its own constraints:

- Fluid's compiled templates are Liquid templates and render like parsed ones, except for a few unsupported features listed in [compiled templates](guide/template-generator.md).
- RazorSlices templates are Razor, so they contain C# code and can never come from users. RazorSlices requires ASP.NET Core.
- Lissic templates have no expressions or conditions, only a choice between branches by a value. The data has to be copied into the classes it generates, and values are only HTML-encoded with a filter.

Tested on 12/25/2026 on the same machine as the results above, with
- RazorSlices 0.12.2
- Lissic 0.4.0

<details>

<summary>Benchmark.NET data</summary>

```

BenchmarkDotNet v0.16.0-preview.2, macOS 27.3.1 (26C91) [Darwin 27.3.0]
Apple M4 Pro, 1 CPU, 14 logical and 14 physical cores
Memory: 48 GB Total, 25.85 GB Available
.NET SDK 11.0.100
  [Host]     : .NET 11.0.0 (11.0.0, 11.0.26.53018), Arm64 RyuJIT armv8.0-a
  DefaultJob : .NET 11.0.0 (11.0.0, 11.0.26.53018), Arm64 RyuJIT armv8.0-a

```
| Method                           | Categories | Mean      | Error     | StdDev    | Ratio | Gen0    | Gen1   | Allocated | Alloc Ratio |
|--------------------------------- |----------- |----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| HandWritten_Render               | String     |  4.686 μs | 0.0324 μs | 0.0287 μs |  0.32 |  5.3406 | 0.3281 |   44720 B |        1.20 |
| Fluid_Render                     | String     | 14.514 μs | 0.0639 μs | 0.0567 μs |  1.00 |  4.4403 |      - |   37177 B |        1.00 |
| Fluid_SourceGenerated_Render     | String     |  9.267 μs | 0.0215 μs | 0.0180 μs |  0.64 |  4.4098 | 0.0610 |   37113 B |        1.00 |
| RazorSlices_Render               | String     | 11.069 μs | 0.0546 μs | 0.0484 μs |  0.76 |  6.6986 | 0.6561 |   56112 B |        1.51 |
| Lissic_Render                    | String     | 11.150 μs | 0.2089 μs | 0.1954 μs |  0.77 | 10.1166 | 1.5106 |   84744 B |        2.28 |
|                                  |            |           |           |           |       |         |        |           |             |
| Fluid_RenderUtf8                 | Utf8       | 13.808 μs | 0.0604 μs | 0.0565 μs |  1.00 |  2.2888 | 0.0305 |   19225 B |        1.00 |
| Fluid_SourceGenerated_RenderUtf8 | Utf8       |  9.158 μs | 0.0441 μs | 0.0413 μs |  0.66 |  2.2888 | 0.0305 |   19161 B |        1.00 |
| RazorSlices_RenderUtf8           | Utf8       |  7.012 μs | 0.0319 μs | 0.0298 μs |  0.51 |  0.6866 |      - |    5792 B |        0.30 |
| Lissic_RenderUtf8                | Utf8       | 10.489 μs | 0.0507 μs | 0.0450 μs |  0.76 |  8.0414 | 1.3580 |   67280 B |        3.50 |
| Lissic_PrebuiltModel_RenderUtf8  | Utf8       |  4.653 μs | 0.0167 μs | 0.0148 μs |  0.34 |       - |      - |         - |        0.00 |

</details>
