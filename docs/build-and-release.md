# 构建与发布（Build & Release）

本文说明 Scorpio.Aspect 的 Cake 构建脚本、GitHub Actions 持续集成、覆盖率、SonarCloud 分析，以及 NuGet 发布约定。

## 1. 概览

- **构建系统**：Cake 6.2.0（`.config/dotnet-tools.json` 固定版本），由 `build.ps1` / `build.sh` / `build.cmd` 调用。
- **CI**：GitHub Actions `windows-latest` + .NET SDK `10.0.100`，工作流为 `.github/workflows/ci.yml`。
- **覆盖率**：`coverlet.collector` 通过 `coverlet.runsettings` 以 XPlat Code Coverage 收集 OpenCover，ReportGenerator 5.5.11 生成 HTML。
- **静态分析**：SonarCloud 项目 `project-scorpio_Scorpio.Aspect`，组织 `project-scorpio`；工作流已映射 `SONAR_TOKEN`，真实 `main` 分析完成且质量门禁为 `OK`；详见第 5 节。
- **发布**：三个可打包项目 `Scorpio.AspectCore`、`Scorpio.Castle.Core`、`Scorpio.Autofac`，单版本组，包版本来自 `versions.props`。
- **依赖策略**：`Scorpio` 包按 `Directory.Packages.props` 集中管理的 `0.1.5` 版本还原（`nuget.config` 的 `packageSourceMapping` 将 `Scorpio` / `Scorpio.*` 指向 MyGet 的 `myget-project-scorpio` 源，其余包走 nuget.org）；仓库内仅 `Scorpio.Autofac` 以 `ProjectReference` 引用 `Scorpio.Castle.Core`。CI 不需要检出 Scorpio.Core 源码。
- **旧入口**：`appveyor.yml` 已移除；`build/*.cake` 的环境判断暂时保留 AppVeyor 分支以便过渡，但不再作为项目 CI 使用。

## 2. 本地入口

前置条件：已安装 .NET SDK；脚本会按 `build.config` 的 `DOTNET_VERSION`（当前 `10.0.100`）检查版本，未满足时尝试用 dotnet-install 脚本安装到仓库的 `.dotnet` 目录。测试默认只运行 `net10.0`，需装好对应运行时；首次还原依赖时需要能访问 nuget.org 与 MyGet 源。

```powershell
# Windows PowerShell 5.1 或 PowerShell 7
./build.ps1 --openCoverage=false
./build.ps1 --target=Build --configuration=Release
./build.ps1 --target=Clean
./build.ps1 --target=Package --configuration=Release
```

```bash
# Bash（Linux / macOS / WSL / Git Bash）
./build.sh --openCoverage=false
```

Windows 也可运行 `build.cmd`。入口脚本职责：

1. 校验/准备 .NET SDK，设置 `DOTNET_CLI_TELEMETRY_OPTOUT=1`、`DOTNET_NOLOGO=1`。
2. `dotnet tool restore` 还原固定版本工具。
3. `dotnet tool run dotnet-cake -- ./build.cake --bootstrap`，再带剩余参数运行 `build.cake`。

`--openCoverage=false` 只跳过本地 HTML 报告的浏览器打开动作，覆盖率仍会收集和汇总。

## 3. Cake 参数与目标

| 参数 | 默认值 | 说明 |
| --- | --- | --- |
| `--target=<名称>` | `Default` | `Clean` / `Build` / `Test` / `Sonar` / `Package` / `Publish` / `Default` |
| `--configuration=<名称>` | 本地 `Debug`；CI `Release` | 透传为 `-c` 与 MSBuild `Configuration` |
| `--openCoverage=false` | `true` | `false` 时不自动打开 `.coverreports/index.html` |

| 目标 | 执行条件 | 实际工作 |
| --- | --- | --- |
| `Clean` | 始终 | 清理 `src` / `test` 的 `bin`、`obj`，以及 `artifacts`、`TestResults`、`.coverreports` |
| `Build` | 仅本地运行 | 逐个构建 `src/**/*.csproj` 再 `test/**/*.csproj` |
| `Test` | 仅本地运行 | `net10.0` 测试，收集 OpenCover，生成并打开 HTML 报告 |
| `Sonar` | 仅在 CI 运行 | 有 `SONAR_TOKEN` 时 SonarScanner begin → Build + Test → end；无 token 时警告并按本地方式 Build + Test，结束一次 CI 的 fallback 构建/测试 |
| `Package` | `IsPublish` 为真 | 打包解决方案内的项目，生成 `.nupkg` 与 `.snupkg` |
| `Publish` | `IsPublish` 为真 | 逐个推送普通包，再推送符号包；缺 API key 或包则失败 |
| `Default` | 始终 | 依赖 `Test`、`Sonar`、`Package`、`Publish`；各任务按上述条件自动跳过 |

> `Default` 入口会按条件跳过不适用目标并成功结束；显式指定一个被条件跳过的目标（例如本地 `--target=Sonar`，或普通分支 `--target=Publish`）时 Cake 会报 `Could not reach target ... since it was skipped due to a criteria.` 并以非零退出。这是 Cake 的行为，不是脚本错误。

`Build` 按项目（不是整个 `.sln`）构建，是为了在 CI 上对源码项目和测试项目一致使用 `Configuration=Release`、`Version`、`FileVersion` 与 `PackageVersion`；测试使用的 `Scorpio.Aspect.sln` 包含项目引用，如果直接构建解决方案可能在跨配置引用时回落为 `Debug`。当前仓库根目录同时存在旧 `.sln` 与 `.slnx`，Cake 的 `./**/*.sln` 匹配到 `Scorpio.Aspect.sln`；`Test` 对它运行测试，`Package` 对它打包（测试/测试基础设施的 `IsPackable=false` 不产出包）。

## 4. 测试与覆盖率

- 测试目标框架：仅 `net10.0`；`--no-build`，复用前一步构建输出。
- `coverlet.runsettings`：收集器 `XPlat Code Coverage`，格式 `opencover`，排除 `**/test/**` 与 `GeneratedCodeAttribute`、`CompilerGeneratedAttribute`。
- 原始覆盖率：`TestResults/**/coverage.opencover.xml`。
- 汇总报告：`.coverreports/index.html`，由 ReportGenerator 生成（`Html`，只包含 `Scorpio.AspectCore`、`Scorpio.Castle.Core`、`Scorpio.Autofac` 三个自有产品程序集）。原始 OpenCover 文件仍由各测试项目完整生成，供 SonarCloud 使用。
- 没有任何 OpenCover 文件时 `GenerateReports` 抛 `No OpenCover coverage reports were produced under ./TestResults.`，不会静默成功。
- 测试解决方案里 `Scorpio.TestBase`、`Scorpio.Aspect.TestBase` 是共享基础设施、没有可发现测试，`dotnet test` 输出“没有可用测试”属于正常现象；三个实际测试项目为 `Scorpio.AspectCore.Tests`、`Scorpio.Castle.Core.Tests`、`Scorpio.Autofac.Tests`。
- CI 上传 `TestResults/**` 与 `.coverreports/**` 为 `test-results-<run_number>-<run_attempt>` 运行包，保留 14 天。

本地覆盖率示例（手动调试单项目）：

```powershell
dotnet test test/Scorpio.Autofac.Tests/Scorpio.Autofac.Tests.csproj -c Release `
  --settings ./coverlet.runsettings --collect:"XPlat Code Coverage" `
  --results-directory TestResults
```

## 5. SonarCloud（已启用）

- 脚本中的 `SonarProjectKey` 为 `project-scorpio_Scorpio.Aspect`，组织为 `project-scorpio`，服务器为 `https://sonarcloud.io`，scanner 版本为 12.2.0。
- 工作流在主构建步骤 `env` 中映射 `SONAR_TOKEN`（由组织层提供，不写入仓库）；SonarCloud 的 Automatic Analysis 已关闭，由 CI 扫描上传报告。项目默认主分支为 `main`，已绑定 `Sonar way` 质量门禁。
- 有 token 的流程为：`dotnet tool run dotnet-sonarscanner -- begin ...` → 构建、测试 → `end`。begin 参数包含项目/组织/host，排除 `**/bin/**`、`**/obj/**`、`**/artifacts/**`、`**/TestResults/**`、`**/.coverreports/**`、`**/.dotnet/**`、`**/tools/**`，覆盖率额外排除构建脚本，以及 `sonar.cs.opencover.reportsPaths=TestResults/**/coverage.opencover.xml`。没有 token 时 `Sonar` 目标警告并回退为 `Build()` + `Test()`，测试与覆盖率仍运行。
- PR 参数：`sonar.pullrequest.key`、`sonar.pullrequest.branch`、`sonar.pullrequest.base`。非 PR 只在分支不是 `main` 时加 `sonar.branch.name=<branch>`；tag 运行的分支名提取自 `GITHUB_REF`。
- token 只通过环境变量传给 scanner，不拼进命令行，也不打印。Quality Gate 是 SonarCloud 的独立结论，不由脚本直接判定；本次真实分析的状态与覆盖率见 [验证记录](verification.md)。

## 6. 版本规则

- `versions.props` 保存 `VersionMajor`、`VersionMinor`、`VersionPatch`、`VersionSuffix`、`VersionBuild`（自 2022-09-21 起的天数）。
- `AssemblyVersion = $(VersionPrefix).$(VersionBuild)` 仍来自 `versions.props`。
- Cake 的 `Build` / `Package` 通过 MSBuild 属性传入：
  - `Version` = `PackageVersion` = `Major.Minor.Patch[-suffix]`；`dev` 每日构建在非空后缀时追加 `-dev.<build>`，空后缀时得到 `dev.<build>`。
  - `FileVersion` = `VersionPrefix.<buildNumber>`。
- 构建号：AppVeyor 用其 `Build.Number`；GitHub Actions 用 `GITHUB_RUN_NUMBER`（正整数，否则抛错）；本地用自 2017-01-01 UTC 起的天数（`Util.CreateStamp`）代替，仅进入 FileVersion/预发布后缀位置。
- **普通 tag（`refs/tags/v*`）**：正式版本，版本字符串等于已提交的 `VersionSuffix`（当前为空 → `0.1.5`）。
- **`dev` 分支非 PR 的 push**：每日预发布 `0.1.5-dev.<GITHUB_RUN_NUMBER>`；若配置了后缀如 `rc.1` 则得到 `0.1.5-rc.1-dev.<run>`。
- **本地 / 普通分支 / PR / `main`**：可构建和测试，版本不带 `-dev`；不会打包发布（只有 Package/Publish 被调用时使用上述 Version 规则）。

## 7. GitHub Actions 行为

`.github/workflows/ci.yml` 结构：

- 触发：`push` 到 `main`、`dev`、tags `v*`；`pull_request` 面向 `main`、`dev`；`workflow_dispatch`。
- `permissions: contents: read`；concurrency 按 workflow + ref 分组，PR 自动取消旧运行。
- 单一 job `windows-latest`，timeout 45 分钟。
- `actions/checkout@v7`（`fetch-depth: 0`）；`actions/setup-dotnet@v6`（`dotnet-version: '10.0.100'`）。
- 一个主要步骤 `.\build.ps1`（pwsh），把 `SONAR_TOKEN`、`NUGET_API_KEY`、`NUGET_SOURCE`、`NUGET_SYMBOL_SOURCE` 四个 secret 映射到环境；之后两个 `always()` 的上传步骤（`actions/upload-artifact@v7`，`include-hidden-files: true`，`if-no-files-found: ignore`，保留 14 天）：
  - `test-results-<run_number>-<run_attempt>`：`TestResults/**`、`.coverreports/**`；
  - `packages-<run_number>-<run_attempt>`：`artifacts/*.nupkg`、`artifacts/*.snupkg`。

| 事件 | 示例 ref | 运行目标 | 是否打包/发布 |
| --- | --- | --- | --- |
| PR → `main` / `dev` | `GITHUB_REF=refs/pull/12/merge` | Sonar（有 token 分析；无 token 回退构建+测试） | 否（`IsPullRequest=true`） |
| push 到 `main` | `refs/heads/main` | Sonar（有 token 分析；无 token 回退） | 否（非 release、非 dev） |
| push 到 `dev` | `refs/heads/dev` | Sonar（有 token 分析；无 token 回退）→ Package → Publish | 是（`IsDaily=true` 且非 PR）；版本带 `-dev.<run>` |
| push tag `vX.Y.Z` | `refs/tags/vX.Y.Z` | Sonar（有 token 分析；无 token 回退）→ Package → Publish | 是（`IsRelease=true`）；正式版本 |
| 其他分支 push / manual | `refs/heads/feature/...` | Sonar（有 token 分析；无 token 回退） | 否 |

说明：

- `IsPublish => !IsPullRequest && (IsRelease || IsDaily)`；所以**即使 PR 的来源分支是 `dev` 或目标为 `dev` 也不发布**。
- PR 的 `PullRequestKey` 从 `refs/pull/<number>/merge` 解析；`Branch=GITHUB_HEAD_REF`，`BaseBranch=GITHUB_BASE_REF`。push 的 `Branch` 取 `GITHUB_REF` 的 names 部分；tag 取 tag 名。
- `IsRunningOnGitHubActions` 以 `GITHUB_ACTIONS=true` 判断；`IsLocalBuild` 为两者都不是；`IsRunningOnCI` 为 GHA 或 AppVeyor。
- `build.ps1` 只负责调用；任何目标失败（测试、Scanner、打包、缺密钥发布）都会让步骤非零退出，GitHub Actions job 标红。
- 实际上传的 `packages-*` artifact 只在有包文件时生成。PR 不打包，因而只有 test-results artifact，这是正常现象。真实 `main` 分析已启用 SonarCloud，检查质量门禁时应查看该分支的最新分析结果。

## 8. 仓库 Secrets

在 GitHub 仓库 `Settings → Secrets and variables → Actions`（或组织层）配置；PR 来自 fork 时不会获得 secret。Aspect 仓库自身没有单独的 Actions secret，真实运行由组织层提供的 `SONAR_TOKEN` 生效。

| Secret | 是否必需 | 用途 |
| --- | --- | --- |
| `SONAR_TOKEN` | 已有组织级配置（未设置时回退） | 供 SonarScanner 上传覆盖率与静态分析；未设置时流水线仍构建并测试 |
| `NUGET_API_KEY` | 发布必需 | 推包 API key；缺失时 dev/tag 发布失败（无发布事件时不校验） |
| `NUGET_SOURCE` | 可选 | 普通包源；空则用 `https://www.myget.org/F/project-scorpio/api/v2/package` |
| `NUGET_SYMBOL_SOURCE` | 可选 | 符号包源；空则与普通包源相同 |

Cake 同时兼容旧环境变量名（`NugetApiKey`、`NugetPushUrl`、`SymbolsPushUrl`），工作流当前映射上述大写名称。原自定义 `build.ps1` 使用 `NUGET_SOURCE` 与 `NUGET_API_KEY`，迁移后保留了这两个命名。不要把密钥写入 `nuget.config`、提交记录或构建日志。使用本地目录作为推送目标时只落普通 `.nupkg`，`.snupkg` 不会存档在该目录源。

## 9. 发布流程与包校验

1. 在 `feature/*` 或 `fix/*` 分支完成修改（不要直接推未受保护的 `main` 前请先核对分支策略；推荐 PR）。
2. 本地运行 `./build.ps1 --openCoverage=false`，确认全部测试与 `.coverreports/index.html`。
3. 需要版本变更时修改 `versions.props` 的 Major/Minor/Patch；提交 PR 等待 PR CI。
4. 合并后在 `main` 的合并提交上创建 `vX.Y.Z` tag 并推送：`git tag v0.1.5 <sha>; git push origin v0.1.5`。
5. Actions 的 `Publish` 生成三个普通包及符号包：
   - `Scorpio.AspectCore`
   - `Scorpio.Castle.Core`
   - `Scorpio.Autofac`
6. 在 `packages-<run>-<attempt>` artifact 中核对，或从日志核对。`Scorpio.Autofac` 同时依赖 `Scorpio.Castle.Core`（同版本）与 `Scorpio 0.1.5`；`Scorpio.AspectCore`、`Scorpio.Castle.Core` 依赖 `Scorpio 0.1.5`，还原时需 MyGet 源可用。
7. `dev` 分支的每次非 PR 推送自动发布 `-dev.<run>` 每日包到 `NUGET_SOURCE`；如不需要发布，请勿配置 `NUGET_API_KEY` 或不要向 `dev` 推代码。

包版本以 `versions.props` 为准；`main` 当前为 `0.1.5`。发布前建议确认 NuGet/MyGet 源和 `NUGET_API_KEY` 权限是否支持推送三个包及符号包。

## 10. 迁移验证与相关文件

- 本地/模拟/真实 Actions 证据见 [verification.md](./verification.md)。
- 构建入口：`build.ps1`、`build.sh`、`build.cmd`、`build.cake`、`build.config`；实现：`build/buildcontext.cake`、`build/build.cake`、`build/version.cake`、`build/util.cake`、`build/index.cake`；工具清单：`.config/dotnet-tools.json`；工作流：`.github/workflows/ci.yml`；覆盖率：`coverlet.runsettings`。
- 旧 `appveyor.yml` 不再存在；原 `build.ps1` 的 `-Target` / `-Configuration` 参数式入口由 Cake 的 `--target=` / `--configuration=` 取代。手工 `dotnet restore/build/test/pack` 仍可用于单项目调试。
