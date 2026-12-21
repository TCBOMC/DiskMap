# DiskMap

基于 WinUI 3 + Win2D 的磁盘空间可视化工具。界面以 Treemap（矩形树图）展示目录与文件的占用情况，扫描核心用 Rust 编写，通过原生库调用；同时提供命令行模式做批量扫描与导出。
<img width="1362" height="891" alt="图片" src="https://github.com/user-attachments/assets/c9fec856-a7ff-4c3b-b800-187edb9e27aa" />

## 功能

- **可视化**：矩形树图展示磁盘/目录占用，方块面积对应文件大小，支持逐层进入目录、返回上级。
- **扫描**：Rust 原生扫描核心（`core/`，cdylib），支持多线程、增量刷新；扫描中可随时取消。
- **过滤**：与 Windows 资源管理器搜索框一致的语法（AQS），如 `kind:video size:>1GB`、`ext:mp4 datemodified:last week`、`name:report OR ext:pdf`、`size:100MB..1GB`、`name:(index OR timeline)`。支持 `ext:` `kind:` `type:` `size:` `datemodified:` `datecreated:` `date:` `name:` `folder:`/`under:` `System.ItemPathDisplay:`、`AND`/`OR`/`NOT`/`-`、括号与引号；字符串默认按 `$<` 词首匹配（子串用 `~=`/`~~`）；匹配目录时保留整棵子树。
- **多标签与分屏**：多个标签页各自独立视图，标签可拆分到左右分屏，分屏缝可拖动调整占比。
- **文件操作**：右键菜单与快捷键支持剪切 / 复制 / 粘贴 / 重命名 / 删除；Ctrl / Shift 多选，粘贴仅对单选文件夹生效。
- **导出**：设置菜单可导出 TSV；命令行模式支持导出 TSV / JSON / CSV。
- **外观**：浅色 / 深色 / 跟随系统主题，标题栏与系统按钮跟随主题。

## 环境要求

- Windows 10 1809（build 17763）及以上
- .NET 8 SDK
- Rust 工具链（仅重新编译扫描核心 `core/` 时需要）
- Visual Studio 2022（含 Windows 应用开发工作负载）或仅用 `dotnet build`

项目使用 WinUI 3（WindowsAppSDK）、Microsoft.Graphics.Win2D，unpackaged x64 部署。发布时 .NET 运行时与 Windows App SDK 均为自包含（`SelfContained=true` + `WindowsAppSDKSelfContained=true`），依赖随安装包一起安装，目标机器无需预装 .NET。

## 构建与运行

```bash
dotnet build -p:Platform=x64 -c Release
cd bin\x64\Release\net8.0-windows10.0.19041.0\win-x64
DiskMap.exe
```

带初始路径启动图形界面：

```bash
DiskMap.exe gui D:\Projects
```

重新构建 Rust 扫描核心（生成 `diskmapper_core.dll`）：

```bash
cd core
cargo build --release
```

## 命令行模式

第一个参数不是 `gui` / `--gui` 时进入命令行扫描模式。`scan` 前缀可省略。

```
DiskMap.exe [scan] <path> [选项]

  -o, --out <file.tsv>     导出精确字节 TSV（pathfile / sizebytes / disksizebytes / isfile）
  -t, --threads <N>        扫描线程数（默认自动）
  -f, --filter <expr>      资源管理器搜索语法过滤，如 "kind:video size:>1GB"
      --top <N>            控制台显示最大的 N 项目录/文件（默认 20）
      --json <file>        导出 JSON
      --csv <file>         导出 CSV
  -q, --quiet              只输出摘要
  -h, --help               显示帮助
      --version            显示版本
```

示例：

```bash
DiskMap.exe scan D:\ --out d.tsv --threads 32 --top 30
DiskMap.exe "D:\Projects" --filter "ext:py size:>1MB"
```

## 配置

界面设置保存在 `%LOCALAPPDATA%\DiskMap\settings.json`，包含上次路径、过滤表达式、线程数、主题和刷新帧率。

## 打包

`.github/workflows/build-installer.yml` 在 push、打 `v*` tag 或手动触发时构建安装包：
- push 更新版本号（build 递增），上传 Actions artifact；
- 打 tag 或手动选择 major/minor/patch 递增时，额外发布 GitHub Release。

Release 更新说明优先取仓库内的 `.github/release-notes/<tag>.md`（如 `.github/release-notes/v1.1.8.md`），
其次取附注标签的标签说明（`git tag -a v1.1.8 -m "更新说明"`）；两者都没有时回退为 GitHub 自动生成的变更说明。
自定义说明末尾会自动附加从上一个标签到当前标签的 Full Changelog 对比链接。

Inno Setup 脚本为 `installer/DiskMap.iss`，语言文件在 `installer/Languages/`。

## 许可证

MIT © 2026 TRSEIMC
