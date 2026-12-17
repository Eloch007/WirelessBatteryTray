# SignPath 签名流程

项目仓库：<https://github.com/Eloch007/WirelessBatteryTray>

本文说明如何用 **SignPath Foundation** 的免费开源代码签名，为正式发布的
`WirelessBatteryTray.exe`、`Install.ps1`、`SetupWizard.ps1` 和 `Uninstall.ps1` 添加 Authenticode 签名。

> 当前状态：工作流、artifact configuration 和文档已经加入仓库；**仍需在 SignPath 申请、
> 完成项目配置并在 GitHub 填写 Secret/变量**。在这些完成前，现有的 Release 仍是
> 未签名构建；正式签名将在下一次成功的 signed release 工作流中产生。

## 1. 申请 SignPath Foundation

1. 打开 <https://signpath.org/apply>，填写开源项目申请。
2. 项目信息：
   - Repository：`https://github.com/Eloch007/WirelessBatteryTray`
   - License：GPL-3.0
   - Language / platform：C# on .NET Framework 4.x, Windows
   - Build：`pwsh -NoProfile -File ./build.ps1`，测试包含在构建脚本中
   - Release workflow：`.github/workflows/signpath-release.yml`
3. 申请前确认：
   - 仓库公开（当前已是 Public）
   - 项目持续维护，不包含专有组件
   - 只签由本项目源码构建的产物
   - 签名构建只使用 GitHub 托管 runner（本工作流固定为 `windows-latest`）

申请是否通过、以及审核时间由 SignPath Foundation 决定。

## 2. SignPath 批准后配置项目

在 SignPath.io 中完成以下设置（具体菜单以 SignPath 当前界面为准）：

1. 在 Organization 中添加并关联可信构建系统 **GitHub.com**。
2. 安装 [SignPath GitHub App](https://github.com/apps/signpath)，授权访问
   `Eloch007/WirelessBatteryTray`。
3. 创建 GitHub 类型的 SignPath 项目，例如 project slug：`wireless-battery-tray`。
4. 创建签名策略，例如 signing policy slug：`release-signing`。
   建议保留手动审批，这样每次正式签名请求在 SignPath 中批准后才会继续。
5. 创建 artifact configuration，slug 建议为：`windows-authenticode`，内容直接粘贴
   [windows-authenticode.xml](../.signpath/artifact-configurations/windows-authenticode.xml)：

   ```xml
   <artifact-configuration xmlns="http://signpath.io/artifact-configuration/v1">
     <zip-file>
       <pe-file path="WirelessBatteryTray.exe">
         <authenticode-sign/>
       </pe-file>
       <powershell-file path="Install.ps1">
         <authenticode-sign/>
       </powershell-file>
       <powershell-file path="SetupWizard.ps1">
         <authenticode-sign/>
       </powershell-file>
       <powershell-file path="Uninstall.ps1">
         <authenticode-sign/>
       </powershell-file>
     </zip-file>
   </artifact-configuration>
   ```

6. 创建一个具有该签名策略 **submitter** 权限的 SignPath API token。

## 3. 在 GitHub 配置 Secret 和变量

进入仓库 **Settings → Secrets and variables → Actions**：

### Secret

| 名称 | 内容 |
|---|---|
| `SIGNPATH_API_TOKEN` | 上一步生成的 SignPath API token（只放在 Secret，不要提交进仓库） |

### Repository variables

| 名称 | 示例值 |
|---|---|
| `SIGNPATH_ORGANIZATION_ID` | SignPath Organization ID（UUID，以 SignPath 显示为准） |
| `SIGNPATH_PROJECT_SLUG` | `wireless-battery-tray` |
| `SIGNPATH_SIGNING_POLICY_SLUG` | `release-signing` |
| `SIGNPATH_ARTIFACT_CONFIGURATION_SLUG` | `windows-authenticode` |

这些值必须与 SignPath 项目中实际创建的 slug 一致。

## 4. 运行签名发布

### 手动验证签名

GitHub → **Actions** → **SignPath signed release** → **Run workflow**（分支选 `main`）。

工作流会：

1. 用 `build.ps1` 构建并运行 131 项测试；
2. 把 `dist\WirelessBatteryTray.exe`、`dist\Install.ps1`、`dist\SetupWizard.ps1`、`dist\Uninstall.ps1`
   作为 GitHub Actions artifact 上传；
3. 通过 `signpath/github-action-submit-signing-request@v3` 提交签名请求；
4. 等待 SignPath 审批（一次签名请求最长等待 3600 秒；SignPath 通知后请及时批准）；
5. 下载签名后的文件，用 `Get-AuthenticodeSignature` 验证四个文件的 `Status` 为 `Valid`；
6. 用签名后的文件重新打包 `release\*.zip`，并上传为工作流 artifact；
7. 手动运行（不是 tag）不会创建 GitHub Release，只生成签名后的 artifact 供检查。

### 发布正式签名版本

推送一个版本 tag，例如：

```powershell
git tag v2.5.1
git push origin v2.5.1
```

tag 触发相同构建、签名、校验和打包流程；成功后会自动创建（或更新）对应的
GitHub Release 并上传安装包、源码包和 SHA256SUMS。

之后在 SignPath 中批准这次签名请求，等待 Actions 完成；`Get-AuthenticodeSignature`
会验证最终安装包内的 EXE 与 PowerShell 脚本。

## 5. 签名范围与边界

- 签名清单：`WirelessBatteryTray.exe`、`Install.ps1`、`SetupWizard.ps1`、`Uninstall.ps1`
- `安装.cmd` / `卸载.cmd` 只是几行启动器，目前**不在** SignPath 的签名清单内
- SignPath Foundation 的证书签发给 SignPath Foundation，因此签名发布者会显示为
  SignPath Foundation，而不是个人开发者
- 签名可减少 SmartScreen/Smart App Control 的未签名/未知发布者问题，但
  SmartScreen 信誉和 Smart App Control 的判定仍由 Microsoft 的智能服务决定，
  签名不保证每台电脑第一次下载都完全没有提示
- `build.ps1`、`package.ps1` 等开发脚本不在签名范围内；用户下载安装包时实际运行的
  安装脚本和程序在签名范围内

本地离线打包 `package.ps1` 仍会生成未签名 zip，不受本工作流影响。

## 官方参考

- <https://signpath.org/>
- <https://signpath.org/terms.html>
- <https://docs.signpath.io/trusted-build-systems/github>
- <https://docs.signpath.io/artifact-configuration/examples>
- <https://github.com/SignPath/github-action-submit-signing-request>
