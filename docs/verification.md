# CI 迁移验证记录

本记录对应把 Scorpio.Aspect 的原 AppVeyor 流程迁移到 GitHub Actions 的 `ci/github-actions` 分支，并保留 2026-12-20 覆盖率口径与 SonarCloud 启用的复验。环境为 Windows、Windows PowerShell 5.1、本机 .NET SDK 10.0.103 / 11.0.100、GitHub Actions `windows-latest`。旧统计保留为迁移时历史，最新有效口径见第 4 节。

## 1. 本地入口

命令（仓库根目录）：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 --openCoverage=false
```

- 结果：PASS，退出码 0；`Clean → Build → Test → Sonar(generate report) → Default`，本地 `Sonar / Package / Publish` 被跳过，覆盖率报告正常生成并汇总。
- 构建：3 个源码项目 + 5 个测试项目全部构建成功（Debug 全目标）；构建日志每个项目 0 warnings / 0 errors。
- 测试（`net10.0`）：`Scorpio.AspectCore.Tests` 34 通过、`Scorpio.Castle.Core.Tests` 18 通过、`Scorpio.Autofac.Tests` 28 通过，共 **80 通过，0 失败，0 跳过**；`Scorpio.TestBase`、`Scorpio.Aspect.TestBase` 无可发现测试（正常）。
- 覆盖率：迁移时（旧口径）`TestResults/**/coverage.opencover.xml` 生成 5 份，原始 sequence points 511 / 807（约 63.3%）包含测试基础设施/生成代码，不能代表 Aspect 产品代码质量。修复后的报告只聚合三个自有产品程序集，本地行覆盖 `99.5%`、分支覆盖 `92.4%`；详见第 4 节。

## 2. GitHub Actions 环境模拟（本地进程）

模拟 GHA 时显式清空 `SONAR_TOKEN`、`NUGET_API_KEY`（或仅在支持发布的场景设置临时本地目录源与占位 key），验证真实脚本的 GHA 分支行为。未在此模拟真实远程推送或缺失 `NUGET_API_KEY` 的失败路径。

| 场景 | 设置要点 | 预期 / 实际 |
| --- | --- | --- |
| 本地默认入口 | 无 GHA 环境变量，`--openCoverage=false` | EXIT 0；Clean→Build→Test；80 测试通过；生成 5 份 OpenCover 与 HTML 报告；`artifacts` 未生成 |
| PR → `dev`，无 token | `GITHUB_ACTIONS=true`, `GITHUB_EVENT_NAME=pull_request`, `GITHUB_REF=refs/pull/77/merge`, `GITHUB_HEAD_REF=feature/demo`, `GITHUB_BASE_REF=dev`, `GITHUB_RUN_NUMBER=9001` | EXIT 0；Sonar 警告 `Skipping Sonar analysis because SONAR_TOKEN is not set.` 后 fallback Build/Test；80 通过；`Package/Publish` 跳过，无 `artifacts` 目录；仍生成 5 份 OpenCover（供上传） |
| `push dev`，无 token，本地目录源 | `GITHUB_ACTIONS=true`, `GITHUB_EVENT_NAME=push`, `GITHUB_REF=refs/heads/dev`, `GITHUB_RUN_NUMBER=7042`, `NUGET_SOURCE=NUGET_SYMBOL_SOURCE=<临时 aspect-dev 目录>`, `NUGET_API_KEY=local-test-key` | EXIT 0；Clean→Sonar fallback（含 Build/Test，80 通过）→Package→Publish；版本 `0.1.5-dev.7042`；`artifacts` 有 3 个普通包 + 3 个 `.snupkg`（`Scorpio.AspectCore`、`Scorpio.Castle.Core`、`Scorpio.Autofac`）；本地文件夹源只新增 3 个普通 `.nupkg` |
| `push tag v0.1.5`，无 token，本地目录源 | `GITHUB_ACTIONS=true`, `GITHUB_EVENT_NAME=push`, `GITHUB_REF=refs/tags/v0.1.5`, `GITHUB_RUN_NUMBER=8055`, `NUGET_SOURCE=NUGET_SYMBOL_SOURCE=<临时 aspect-tag 目录>`, `NUGET_API_KEY=local-test-key` | EXIT 0；Clean→Sonar fallback（80 通过）→Package→Publish；版本 `0.1.5`；`artifacts` 有 3 个普通 `.nupkg` + 3 个 `.snupkg`；本地文件夹源有 3 个普通包。逐个读取 `.nuspec`：id 分别为 `Scorpio.AspectCore`、`Scorpio.Castle.Core`、`Scorpio.Autofac`，version `0.1.5`，authors `Zidan.Wang`，license MIT；每个包都列出全部 7 个目标框架依赖，均含 `Scorpio 0.1.5`（`AspectCore.Extensions.DependencyInjection 2.2.0`；`Castle.Core 5.1.1` + `Castle.Core.AsyncInterceptor 2.1.0`；`Autofac 6.5.0` + `Autofac.Extras.DynamicProxy 6.0.1` + 内部 `Scorpio.Castle.Core 0.1.5`） |

其他说明：

- 模拟 GHA 环境下 `Build`/`Test` 作为 `Sonar` 的无 token fallback 在 `Release` 配置下按项目构建、再对 `.sln` 测试；日志确认测试输出在三个测试程序集上求和为 80。
- 模拟发布写入的都是 `%TEMP%` 下的临时目录源，占位 `NUGET_API_KEY` 仅用于验证脚本流程；没有访问或污染真实 MyGet/NuGet 源。

## 3. GitHub Actions 真实运行（CI 迁移时）

- PR：[#5](https://github.com/project-scorpio/Scorpio.Aspect/pull/5)，来源分支 `ci/github-actions`，提交 `effe88e`。
- 首次真实运行（PR 事件，run [50500497443](https://github.com/project-scorpio/Scorpio.Aspect/actions/runs/50500497443)，run_number `1`）：**成功**。创建于 2026-12-19T14:43:49Z，完成于 14:46:47Z；job `Windows / .NET 10`（ID `155822554819`）用时 **2 分 55 秒**。步骤 `Set up job → Checkout repository → Set up .NET SDK → Build, test, analyze and publish → Upload test and coverage reports → Upload packages → Post ... → Complete job` 全部 success。
- `Build, test, analyze and publish` 日志：`Skipping Sonar analysis because SONAR_TOKEN is not set.`（预期，Aspect 无 Sonar 项目，工作流未映射该 token）；fallback 在 `Release` 下逐项目 restore/build/test，构建 0 error，`net10.0` 测试通过 34 + 18 + 28 = **80，0 失败，0 跳过**；随后 ReportGenerator 生成报告。
- Artifact 仅 `test-results-1-1`（325,902 bytes，未过期）：已下载核对，含 `TestResults/` 下 5 份 `coverage.opencover.xml` 及 `.coverreports/` 72 个文件（包括 `index.html`）。无 `packages-*`，因为 PR 运行 `Package/Publish` 被条件跳过，符合预期。
- 当时的 PR 检查：GitHub Actions `Windows / .NET 10` 为 **SUCCESS**；旧 AppVeyor 检查当时仍为 PENDING，随后已从组织卸载。当时尚未在 SonarCloud 创建/启用本仓库分析；真实 `dev` / tag 的远程发布未在迁移验证中执行，其脚本路径由本地模拟覆盖。

## 4. 2026-12-20：覆盖率口径修正与 SonarCloud 启用

- **问题与范围**：Aspect 通过 NuGet 包引用 `Scorpio`（没有检出/编译 `Scorpio.Core` 源码），原报告把测试基础设施与生成代码混入，旧数据约 63.3%，同时工作流未映射 `SONAR_TOKEN`，SonarCloud 没有项目数据。修复只针对自有产品代码口径与静态分析接入，不改产品逻辑。
- **修改**（提交 `cb8b118`）：`coverlet.runsettings` 的 `Include` 只包含 `[Scorpio.AspectCore]*`、`[Scorpio.Castle.Core]*`、`[Scorpio.Autofac]*`，排除测试/生成代码；ReportGenerator 正向过滤三个自有程序集；Sonar 排除构建目录，新增覆盖率排除 `build.ps1`/`build.sh`/`build.cmd`；`main` 不附加 `sonar.branch.name`；工作流 env 映射 `SONAR_TOKEN`，并关闭了 SonarCloud Automatic Analysis。
- **本地复验**：`powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 --openCoverage=false` 退出 0，Release 构建与测试通过，80 个测试仍全部通过，0 失败/跳过。新的 ReportGenerator 报告只包含 3 个产品程序集：行覆盖 `412/414 = 99.5%`（未覆盖 2 行），分支覆盖 `98/106 = 92.4%`；测试程序集仍有自己的原始收集文件，但被分析口径排除。
- **真实 CI**（修复代码提交 `cb8b11853d057e4e4a9bda5e11e3596d59346155f`，[run 50632732307](https://github.com/project-scorpio/Scorpio.Aspect/actions/runs/50632732307) 对应最终场景；实际 Sonar 分析时间 2026-12-20T13:46:33Z）：`Windows / .NET 10` 完成成功，构建、测试、SonarScanner `begin/end`、上传报告均成功；项目 `project-scorpio_Scorpio.Aspect` 首次绑定 main 为默认分支并绑定 Sonar way 门禁。补充文档后的最新提交 `2897726` 于 2026-12-20T13:55:04Z 重扫，指标与门禁相同。SonarCloud 查询：`Quality Gate=OK`、`overall coverage=87.8%`、`line_coverage=86.0%`、`branch_coverage=93.4%`、`lines_to_cover=329`、`uncovered_lines=46`、`ncloc=1240`、`code_smells=29`、`vulnerabilities=0`、`bugs=0`。本轮因新代码行数为 0，门禁清单只返回 4 项新代码评级/热点条件且均 OK，未出现覆盖率条件；当前覆盖率数据来自整个项目的扫描范围，不应当解读为新代码覆盖率评分。
- **差异说明**：SonarCloud 本次报告 87.8% 与本机 ReportGenerator 99.5% 因可执行行定义、测试程序集/生成代码的收集口径不同而不同；HTML 报告只展示自有三个程序集，Sonar 项目也只包含 Aspect 仓库内文件，不再出现外部 Core 或 build.ps1 的零覆盖率行。若下次有新增可执行代码，门禁会按新代码覆盖率评估。

## 5. 边界与后续

- 本机验证使用临时本地目录源与占位 key，不代表真实 MyGet/NuGet 凭据可用；实际 `dev`/tag 推送需在 GitHub Secrets 配置 `NUGET_API_KEY`（以及需要时的 `NUGET_SOURCE` / `NUGET_SYMBOL_SOURCE`）并观察真实运行。若未配置 key 而触发 `dev`/tag 发布，任务会按脚本设计失败。
- `Scorpio` 依赖仍按原有 `nuget.config` 从 nuget.org/MyGet 还原，本次没有把 `Scorpio.Core` 源码检出或替换为 ProjectReference。
- SonarCloud Aspect 项目已启用并完成真实 main 分析（见第 4 节）；AppVeyor 旧集成已从组织卸载。后续需保持 CI 映射 `SONAR_TOKEN`，并在有新增可执行代码时核对新代码覆盖率门禁。
- PR 合并由仓库维护者按分支保护与评审规则决定；本记录不代替合并操作。
