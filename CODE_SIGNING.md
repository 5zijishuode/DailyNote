# Code signing policy

**DailyNote v1.0.0, v1.1.0 and v1.2.1 are unsigned.** Signing requests use a separate manual workflow. Check the release notes and the signature on `DailyNote.exe` for the status of each version.

**当前状态**　v1.0.0、v1.1.0 和 v1.2.1 免安装版未签名。签名流程已预留，须先获得服务方批准并完成配置。校验值用于检查文件一致性，不能证明发布者身份。

## Roles and review

| Role | Responsible project account | Responsibility |
| --- | --- | --- |
| Committers | [@5zijishuode](https://github.com/5zijishuode) | Maintain source code, tests, build scripts and release files. |
| Reviewers | [@5zijishuode](https://github.com/5zijishuode) | Review external contributions, workflow changes, dependencies and signing configuration before merging. |
| Signing approvers | [@5zijishuode](https://github.com/5zijishuode) | Verify the commit, build origin and release contents. Manually approve or reject each signing request. |

DailyNote currently has one maintainer. The same maintainer performs these roles. Contributors outside this list cannot approve signing requests. Maintainers must use multi-factor authentication for GitHub and SignPath. The CI submitter may request a signature but must have no approval rights.

## Release procedure

1. Build from the [public repository](https://github.com/5zijishuode/DailyNote) on GitHub-hosted Windows runners. Review changes to the build scripts and pinned actions. Run offline tests using synthetic data. Check the version, the packaging allow-list and the contents of both archives. Require both the x64 build and a Windows 11 client test of that same portable executable to pass before requesting a signature.
2. Only a manual run of [Windows signing](https://github.com/5zijishuode/DailyNote/actions/workflows/windows-sign.yml) on `main` for a new version can request signing. The shared [Windows build](https://github.com/5zijishuode/DailyNote/actions/workflows/windows.yml) runs both tests without signing credentials. Submit only `DailyNote.exe` from the selected run. Local builds are ineligible.
3. Before approval, examine the repository, commit, workflow run, product name, file version and intended release. Reject unreviewed or unexpected artifacts. The signing service must enforce the product and version restrictions in the project's [artifact configuration](https://github.com/5zijishuode/DailyNote/blob/main/docs/signpath.xml).
4. Verify the returned Authenticode signature, expected publisher, timestamp and version. Package the verified file without recompiling it, verify archive contents and produce SHA-256 checksums. A failed signing request stops the signed release path. Publication is a separate manual review.
5. For releases explicitly marked as signed through the Foundation, the attribution is **Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)**. This attribution does not apply to unsigned releases.

## Privacy policy

See [数据范围和隐私](SECURITY.md) for local storage, exclusions, credentials and network use. DailyNote processes selected project material locally for preview. Generation sends the user's notes and reviewed excerpts through the chosen Codex or OpenAI API service. Model checks may contact the service without sending report material. See the [OpenAI privacy policy](https://openai.com/policies/privacy-policy/) and [API data controls](https://developers.openai.com/api/docs/guides/your-data). DailyNote does not submit reports to workplace services. GitHub Actions and SignPath are used for software distribution and do not receive users' reports, workspaces or credentials from the application.

## 如何验证免安装版

从[项目发布页](https://github.com/5zijishuode/DailyNote/releases)下载，检查对应版本的签名声明和 `SHA256SUMS.txt`。对声明已签名的版本，在解压目录运行以下 PowerShell 命令，或右键打开 `DailyNote.exe` 的「属性 → 数字签名」。

```powershell
$sig = Get-AuthenticodeSignature -LiteralPath .\DailyNote.exe
$sig.Status
$sig.SignerCertificate.Subject
$sig.TimeStamperCertificate.Subject
```

通过基金会签名的版本应显示 `Valid`，发布者为 `SignPath Foundation`，并包含时间戳。若签名与版本声明不符，请暂停运行并按[安全说明](SECURITY.md#反馈问题)反馈。有效签名不能保证 Windows 一定不显示新文件信誉提醒。
