# builtin-skills

kimi-desktop 自带的内置 skill 源目录（git-tracked）。

## 用途

daimon 内核（其它团队交付的 `daimon-bundle`）会在 `prepare` 阶段把它**自带**的内置 skill
释放到用户的 skills 目录。本目录是 **kimi-desktop 这一侧独立的注入通道**——让我们能用
自己的发布节奏追加 / 更新内置 skill，不必跟随 bundle 版本。

## 工作方式

- **编译期**：[scripts/package-resources.cjs](../scripts/package-resources.cjs)（Step 2.8）把本目录拷到
  `resources/targets/<target>/builtin-skills/`，再由 [scripts/after-pack.cjs](../scripts/after-pack.cjs)
  注入到包内 `<Resources>/resources/builtin-skills/`（与 `daimon-bundle/` 同级）。
- **运行期**：daimon 环境初始化（`DaimonProvisioner.ensureProvisioned`）时，把这里的每个 skill
  释放到 daimon skills 目录（`KIMI_SKILLS_ROOT`），默认 **缺失才拷（skip-if-exists）**——
  不覆盖 daimon 内核已释放或用户已安装的同名 skill。每次启动都会补齐。
  - **托管覆盖机制**：`DaimonProvisioner` 的 `MANAGED_OVERRIDE_SKILLS` 名单里的
    skill 由 desktop app 拥有、随 app 发布更新，释放时**强制覆盖**已存在的同名目录。机制保留，
    当前成员为 `kimi-webmcp` 和 `pptx-surgical`；协议、工具产物与脚本契约随 Desktop 同版更新。
    原成员 `kimi-webbridge` 已随「WebBridge 插件化（默认关）」下线：webbridge 的 skill
    改由市场插件独占供给，desktop 不再注入，且 provision 每次会
    **强制删除** `skillsRoot/kimi-webbridge`（含 daimon prepare 再释放的旧变体）。
    详见 [docs/changes/webbridge-plugin-gated-activation/implementation.md](../docs/changes/webbridge-plugin-gated-activation/implementation.md)。

## 谁来填充本目录

- `example-skill/`（如有）等**纯静态 skill** 直接 git-commit 在此。
- `kimi-webbridge/` **已不再注入**（2026-07 插件化改造）：它的 skill 真源改为插件市场包，
  随插件安装经 daimon `kimiPlugin.installPlugin` 落地。Claw（desktopclaw）链路的
  `kimi-webbridge-desktop` skill 是另一条独立通道（`skills/kimi-webbridge-desktop.zip`
  运行时由 webbridge-skill-installer 部署），与本目录无关。

## 目录结构

每个子目录 = 一个 skill，必须含 `SKILL.md`（YAML frontmatter 带 `name` / `description`），
可附带任意子目录 / 附属文件，与 daimon 内置 skill 同构：

    builtin-skills/
      <skill-name>/
        SKILL.md
        references/...   # 可选附属文件

skill 目录名规则（与 daimon 一致）：小写字母 / 数字开头，仅含小写 / 数字 / 连字符 / 下划线，≤64 字符。

`example-skill/` 是占位示例，落地真实 skill 后可替换或删除。

## 3D Editor 已迁至插件

Skill 源文件已迁至 [插件目录](../packages/edit3d/plugin/skills/3d-editor/SKILL.md)，完整调用名为 `editor:3d-editor`。Skill、SDK 和 CLI 统一由插件分发，不再从本目录注入或随客户端预装。构建和升级方式见 [Edit3D 文档](../packages/edit3d/README.md)。

客户端 staging 仍排除旧 `kimi-edit3d` 目录并清除旧 SDK/CLI 产物，provision 负责清理旧内置 Skill，防止升级时重新启用残留副本。
