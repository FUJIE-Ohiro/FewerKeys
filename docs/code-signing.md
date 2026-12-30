# Code signing policy

**Windows P12 Basic is unsigned. Mac Preview 4.1 uses an ad-hoc signature and has no Apple notarization.** No current release is signed by SignPath Foundation. SHA-256 checks detect differences from the published ZIP but do not authenticate the publisher or guarantee safety.

[Check a ZIP in your browser](https://localvoice.test53578325.chatgpt.site/install.html?lang=en) · [Desktop privacy and removal](privacy.md) · [Release history](https://github.com/FUJIE-Ohiro/FewerKeys/releases)

## Planned scope and approval

Only the public Windows desktop client is proposed for the [SignPath Foundation](https://signpath.org/terms) program. If accepted, signed releases will credit the service as “Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org/)”. This credit does not apply to unsigned releases.

| Role | Responsible maintainer |
| --- | --- |
| Committer and reviewer of external changes | [FUJIE-Ohiro](https://github.com/FUJIE-Ohiro) |
| Release and signing approver | [FUJIE-Ohiro](https://github.com/FUJIE-Ohiro) |

The owner currently holds both roles. Before signing, all team members must have multi-factor authentication enabled on GitHub and SignPath. A maintainer reviews outside contributions. The approver must manually verify the source revision, workflow, build results, file metadata and signing scope for each signing request. No unattended signing is authorized by this policy.

## What may be signed

- Only project-owned Windows executables built from this public repository in the [Windows workflow](../.github/workflows/windows.yml) are in scope. The product name must be FewerKeys and both executables must carry the same version.
- No local developer builds, private prompts, models, unrelated applications or upstream binaries may be submitted for a project signature. Third-party components retain their respective licenses and signatures. See [third-party notices](../THIRD_PARTY.md).
- Before any signed release, verify the signatures of both project executables, package the verified outputs, then generate new SHA-256 checksums for the final ZIP. An unchanged unsigned ZIP must never be relabeled as signed.
- If the release checksum or expected signature disagrees, stop installation and report the release URL and file name in [Issues](https://github.com/FUJIE-Ohiro/FewerKeys/issues). Do not include recordings, transcripts, keys or personal data.

## 中文

Windows P12 Basic 尚未签名。Mac Preview 4.1 只有临时签名，未经 Apple 公证。SignPath 目前没有为这些版本签名。未来如获批，仅由维护者逐次批准公开源码构建的 Windows 自有程序签名。校验值只能对比文件是否一致。若出现恶意软件或文件损坏警告，请停止安装。

## 日本語

Windows P12 Basic は未署名です。Mac Preview 4.1 はアドホック署名のみで Apple の公証は未取得です。現在 SignPath による署名はありません。将来の署名対象は公開ソースから生成した自作の Windows 実行ファイルに限り、毎回管理者が承認します。破損やマルウェアの警告が出た場合はインストールを中止してください。
