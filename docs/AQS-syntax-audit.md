# Windows 资源管理器搜索框语法（AQS）规范与 DiskMap 当前实现对照

> 对照对象：`DiskMap/Services/FilterSpec.cs`、`ScanView.cs`（过滤语义），版本 1.1.7 工作区。
> 复现方式：`DiskMap.exe <目录> --filter "<表达式>"`（CLI 与 GUI 共用同一套 `FilterSpec` / `ScanView`），测试目录为本工作区的 `tools`（37 个文件、4 个目录）。

## 1. 官方文档来源

资源管理器搜索框没有单独的“用户语法手册”，它使用的就是 Windows Search 的 **AQS（Advanced Query Syntax）**。官方一手文档共三处：

| 文档 | 链接 | 作用 |
|---|---|---|
| 以编程方式使用高级查询语法（Windows Search，Windows 7+ 规范 AQS） | <https://learn.microsoft.com/en-us/windows/win32/search/-search-3x-advancedquerysyntax> | 语法产生式、大小写、优先级、14 个运算符全表、值类型、ISO-8601 日期、作用域限制、本地化规则 |
| 高级查询语法（WDS 2.x，页面已标注过时） | <https://learn.microsoft.com/en-us/windows/win32/lwef/-search-2x-wds-aqsreference> | 资源管理器搜索框里最直观的那套 UI 关键字：`kind:`、`folder:`/`in:`、`filename:`/`file`、`ext:`/`fileext`、`size:`、`date:`、`datemodified:`/`modified` 等属性表，以及相对日期表、布尔属性表 |
| System.Kind 属性页 | <https://learn.microsoft.com/en-us/windows/win32/properties/props-system-kind> | `kind:` 的 23 个枚举值与全部助记词（mnemonics），以及扩展名→Kind 映射来自注册表 `HKLM\Software\Microsoft\Windows\CurrentVersion\Explorer\KindMap` |

官方特别说明：
- Windows 7 起，助记关键字（`size:`、`kind:`、`大小:`、`类型:` 等）**只识别当前系统默认 UI 语言**；英文标签只在英文系统生效。`System.*` 规范属性名跨语言通用，官方建议程序一律使用规范语法。
- 资源管理器搜索只作用于当前文件夹及子文件夹。

## 2. 官方语法规范全表

### 2.1 语法产生式（3x 文档原文）

```
<query> ::= <basic query> | ( <query> ) | <query> AND <query> | <query> <query> | <query> OR <query> | NOT <query>
<basic query> ::= <prop>:<basic restr> | <restr>
<prop> ::= <canonical property name> | <property label in UI language>
<basic restr> ::= <value> | <op><value> | NOT <basic restr> | ( <restr> )
<restr> ::= <basic restr> | <restr> AND <restr> | <restr> <restr> | <restr> OR <restr>
<value> ::= <simplevalue> | <simplevalue> .. <simplevalue>
<simplevalue> ::= [] | <word> | <number> | <datetime> | <Boolean> | "..." | <enumeration range>
```

### 2.2 大小写、优先级、限制

- AQS 不区分大小写，**但 `AND` / `OR` / `NOT` 必须全大写**（小写 `and/or/not` 是普通词）。
- `AND` / `OR` 同级，**从左到右**结合：`apple AND pear OR plum` = `(apple AND pear) OR plum`；`apple OR pear AND plum` = `(apple OR pear) AND plum`。
- 空格等价于 `AND`。
- **WDS 2.x 文档明确：`NOT` 与 `OR` 不能在同一查询中混用**，如 `social OR security NOT retirement` 不允许。
- 未写运算符时的默认值：字符串属性假定 `$<`（词首匹配）；其他属性假定 `=`。
- 未指定属性时，Windows Search 搜索**所有属性**（名称、路径、内容等）。

### 2.3 运算符全表（3x 文档）

| 运算符 | 符号 | 官方示例 | 含义 |
|---|---|---|---|
| COP_EQUAL | `=` | `System.FileExtension:=".txt"` | 等于 |
| COP_NOTEQUAL | `≠` `-` `<>` `NOT` `[-]` `- -` | `System.Kind:≠picture`、`System.Kind:NOT picture`、`System.Kind:- -picture` | 不等于；**同一属性上双 NOT 不抵消**，`- -picture` ≡ `-picture` |
| COP_LESSTHAN | `<` | `System.Size:<1kb` | 小于 |
| COP_GREATERTHAN | `>` | `System.ItemDate:>System.StructuredQueryType.DateTime#Today` | 大于 |
| COP_LESSTHANOREQUAL | `<=` `≤` | `System.Size:<=1kb` | 小于等于 |
| COP_GREATERTHANOREQUAL | `>=` `≥` | `System.Size:>=1kb` | 大于等于 |
| COP_VALUE_STARTSWITH | `~<` | `System.FileName:~<"C++ Primer"` | 值以…开头 |
| COP_VALUE_ENDSWITH | `~>` | `System.Photo.CameraModel:~>non` | 值以…结尾 |
| COP_VALUE_CONTAINS | `~=` `~~` | `System.Subject:~=round`、`System.Search.Autosummary:~~round` | 包含子串 |
| COP_VALUE_NOTCONTAINS | `~!` | `System.Author:~!"sanjay"` | 不包含 |
| COP_DOSWILDCARDS | `~` | `System.FileName:~"Mic?osoft W*d"` | DOS 通配符：`?` 一个字符，`*` 零或多个 |
| COP_WORD_EQUAL | `$=` `$$` | `From:$="Sanjay Jacobs"` | 按词顺序匹配整段词 |
| COP_WORD_STARTSWITH | `$<` | `System.Author:$<"San"`、`System.Filename:$<"Micro Exe"` | 按词首匹配 |
| 布尔/范围 | `..` | `System.Size:5kb..10kb`、`System.ItemDate:11/05/04..11/10/04` | 闭区间，含两端 |

### 2.4 值类型（3x 文档）

| 类型 | 写法示例 | 说明 |
|---|---|---|
| 字符串 | `auto` | 不含空白与语法字符；默认按词首匹配 |
| 引号短语 | `"Conclusions: valid"`、`"The ""blue"" team"` | 引号内不解析语法，`""` 表示一个字面引号 |
| 整数 | `5678` | 不能有千位分隔符 |
| 浮点 | `5678.1234` | 规范语法不支持（区域设置差异） |
| 布尔 | `System.StructuredQueryType.Boolean#True` | true/false |
| 空值 | `[]` | 无值；`-[]` / `-[-]` 表示有值 |
| 绝对日期 | `1/26/2010`、`10/15/2002 19:00` | 随区域设置；Windows 8+ 支持 ISO-8601 `YYYY-MM-DDThh:mm:ss`（本地时间）与 `YYYY-MM-DDThh:mm:ssTZD`（带时区） |
| 相对日期 | `today` `tomorrow` `yesterday` `nextweek` `nextmonth`、`this/last/past/next/coming week|month|year` | 也支持星期 `Tuesday`、范围 `Monday..Wednesday`、月份 `February` |
| 枚举/规范值 | `System.Priority#High`、`System.Photo.LightSource#Daylight` | `属性名#枚举名` |

### 2.5 属性关键字

**`kind:everything` 通用属性（WDS 2.x 表）**

| 属性 | 关键字 | 官方示例 |
|---|---|---|
| 标题 | `title` `subject` `about` | `title:"Quarterly Financial"` |
| 状态 | `status` | `status:complete` |
| 日期 | `date` | `date:last week` |
| 修改日期 | `datemodified` `modified` | `modified:last week` |
| 重要性 | `importance` `priority` | `importance:high` |
| 大小 | `size` | `size:> 50`（默认字节） |
| 已删除 | `deleted` `isdeleted` | `isdeleted:true` |
| 是附件 | `isattachment` | `isattachment:true` |
| 收件人 | `to` `toname` | `to:bob` |
| 抄送 | `cc` `ccname` | `cc:john` |
| 公司 | `company` | `company:Microsoft` |
| 位置 | `location` | `location:"Conference Room 102"` |
| 类别 | `category` | `category:Business` |
| 关键字 | `keywords` | `keywords:"sales projections"` |
| 专辑 | `album` | `album:"Fly by Night"` |
| 文件名 | `filename` `file` | `filename:MyResume` |
| 流派 | `genre` | `genre:rock` |
| 作者 | `author` `by` | `author:"Stephen King"` |
| 人员 | `people` `with` | `with:(sonja or david)` |
| 文件夹 | `folder` `under` `path` | `folder:downloads` |
| 扩展名 | `ext` `fileext` | `ext:.txt` |

**作用域/位置（WDS 2.x 与 3x 文档）**

| 位置 | 关键字 | 示例 |
|---|---|---|
| 桌面/文件/Outlook/Outlook Express | `store:desktop` `store:files` `store:outlook` `store:oe` | 3x 规范名：`System.Search.Store:file|mapi|oe|csc` |
| 特定文件夹 | `foldername` `in` | `foldername:MyDocuments`、`in:MyDocuments` |
| 本地驱动器文件夹 | `folder` | `System.ItemFolderNameDisplay:C:"\MyFolder"` |

**按文件种类的专有属性（WDS 2.x 表，节选关键字）**

- `kind:attachment`：`people` `with`
- `kind:contacts`：`jobtitle` `imaddress` `assistantsphone` `assistantname` `profession` `nickname` `spouse` `businesscity` `businesspostalcode` `businesshomepage` `callbackphonenumber` `carphone` `children` `firstname` `lastname` `homefax` `managersname` `pager` `businessphone` `homephone` `mobilephone` `office` `anniversary` `birthday` `webpage`
- `kind:communications`：`from` `organizer` `received` `sent` `subject` `title` `hasattachments` `hasattachment` `attachments` `attachment` `bcc` `bccname` `bccaddress` `ccaddress` `cc` `followupflag` `duedate` `due` `read` `isread` `iscompleted` `incomplete` `isincomplete` `hasflag` `isflagged` `has` `duration`
- `kind:calendar`：`recurring` `isrecurring` `organizer` `by` `from`
- `kind:documents`：`comments` `lastsavedby` `documentmanager` `revisionnumber` `documentformat` `datelastprinted`
- `kind:presentation`：`slidecount`
- `kind:music`：`bitrate` `rate` `artist` `by` `from` `duration` `album` `genre` `track` `year`
- `kind:picture`：`cameramake` `cameramodel` `dimensions` `orientation` `datetaken` `width` `height`
- `kind:video`：`name` `subject` `ext` `fileext`

**布尔属性（WDS 2.x）**：`is:attachment`、`isonline:`、`isrecurring:`、`isflagged:`、`isdeleted:`、`iscompleted:`、`hasattachment:`、`hasflag:`、`is:read`、`is:completed`、`is:incomplete`、`has:flag`、`is:recurring`

**3x 规范属性名**：`System.FileName` `System.FileExtension` `System.Kind` `System.KindText` `System.Size` `System.DateModified` `System.DateCreated` `System.DateAccessed` `System.ItemDate` `System.ItemFolderNameDisplay` `System.ItemPathDisplay` `System.ItemType` `System.ItemTypeText` `System.Search.Store` `System.Search.Contents` `System.Author` `System.Keywords` `System.Priority` `System.IsDeleted` `System.IsRead` `System.Subject` `System.Photo.CameraModel` 等（大小写不敏感）

### 2.6 `kind:` 取值

**WDS 2.x 表**：`everything`、`communications`、`contacts`、`email`、`im`、`meetings`、`tasks`、`notes`、`docs`、`text`、`spreadsheets`、`presentations`、`music`、`pics`、`videos`、`folders`、`favorites`、`programs`；`foldername`/`in` 为文件夹名关键字（非 kind 值）。

**System.Kind 枚举值（Win10）及助记词**：
`calendar`（calendar(s)/meeting(s)/appointment(s)）、`communication`（communication(s)）、`contact`（contact(s)/person/people）、`document`（document(s)/doc/docs）、`email`（email(s)/e-mails/message(s)/mail）、`feed`（feed(s)）、`folder`（folder(s)）、`game`（game(s)）、`instantmessage`（im/ims/instant message(s)）、`journal`（journal(s)）、`link`（link(s)）、`movie`（movie(s)/film(s)）、`music`（music/song(s)）、`note`（note(s)）、`picture`（picture(s)/pic(s)/image(s)/photo(s)）、`playlist`（playlist(s)）、`program`（program(s)）、`recordedtv`（tv）、`searchfolder`（search/saved search）、`task`（task(s)）、`video`（video(s)）、`webhistory`（history/webpage(s)）、`unknown`。

### 2.7 相对日期值（WDS 2.x 表）

- 日：`today` `tomorrow` `yesterday`
- 周/月/年：`this week` `last week` `next month` `past month` `coming year`（3x 文档还列出 `nextweek` `nextmonth` `nextyear` `lastyear` 等连写形式）
- 星期：`Tuesday`、范围 `Monday..Wednesday`
- 月份：`February`
- 规范写法：`System.StructuredQueryType.DateTime#Today|NextMonth|LastYear`

## 3. 当前实现对照结果

以下“当前结果”均为 `DiskMap.exe tools --filter ...` 实测（`tools` 共 37 个文件，其中 `.py` 15 个、`.tsv` 9 个、`.rs` 1 个，`reverse\index` 目录含 5 个文件）。

### A. 明确不一致（已复现，属于缺陷）

| # | 项目 | 官方规范 | 当前行为 | 根因定位 |
|---|---|---|---|---|
| A1 | 属性值带引号 | `System.FileName:~<"C++ Primer"`、`folder:"Conference Room 102"`、`ext:".txt"`、`kind:"video"` 均合法 | `name:"index"` → 0（应 5）；`ext:".py"`、`folder:"spacesniffer"`、`name:~<"ind"` → 0 | `Tokenize` 把整个 token 标 `Quoted=true`，`ParseTermToken` 见 `Quoted` 就跳过属性名解析，把 `name:index` 当普通名称短语 |
| A2 | 属性后括号分组 `<prop>:(<restr>)` | `author:(theresa OR lee)`、`folder:MyDocs`、`System.Kind:NOT (picture OR video)` | `name:(index OR timeline)` → 2（只匹配了 timeline，应 7）；`kind:(folder OR video)` → 0；`size:(>1KB <100KB)` → 0 | `TakeSimpleValue` 把 `(` 当非法值消费，返回 `NeverNode`；残留括号内容再与 `OR` 结合导致语义错乱 |
| A3 | 否定等号 `<>` `!=` `≠`（字符串属性） | `System.Kind:<>picture`、`System.Kind:≠picture` 为“不等于” | `name:<>index`、`name:!=index`、`name:≠index` → 5（等同 `name:=index`，应 37） | `MakeStringCondition` 中 `return negated ? exact : neq;` 写反 |
| A4 | `~~`（COP_VALUE_CONTAINS）、`$=`/`$$`（COP_WORD_EQUAL） | `System.Subject:~=round`、`System.Search.Autosummary:~~round`、`From:$="Sanjay Jacobs"` | `name:~~index` → 0；`name:$=index` → 0 | `MakeStringCondition` 未识别 `~~`（剥离一个 `~` 后按字面 `~index` 匹配）、未识别 `$=`/`$$` |
| A5 | `≤` `≥` | 与 `<=` `>=` 等价 | `size:≥1KB`、`size:≤1KB` → 0 | `ParseSizeCondition` / `ParseDateCondition` / `IsComparatorOnly` 只认 ASCII `<=` `>=` |
| A6 | 字符串属性前的 `=` | `System.FileExtension:=".txt"`、`System.Kind:=picture`、`System.Keywords:=[]` | `ext:=.py`、`kind:=folder`、`System.FileExtension:=".py"` → 0 | `name`/`folder`/`path` 在 `MakeStringCondition` 中剥离 `=`，但 `ext`/`kind`/`type` 分支未剥离 |
| A7 | 同一属性双 NOT 不抵消 | `System.Kind:- -picture` ≡ `System.Kind:-picture` | `kind:- -folder` → 0（应 37） | 否定分支把 `-picture` 整个当值，`TryParseKind` 失败返回 `NeverNode` |
| A8 | 日期 + 空格分隔时间 | `SystemDateModified 10/15/2002 19:00` | `datemodified:2026-12-17 22:23:46` → 0；`datemodified:2026-12-17T22:23:46` → 1 | `ParseDateTerm` 只在相对日期前缀（this/last/…）时吞下一个 token，日期后的 `H:mm[:ss]` 被拆成普通名称词 |
| A9 | 英文星期/月份名（中文系统） | `Tuesday`、`Monday..Wednesday`、`February` | `date:December` → 0（被 InvariantCulture 解析成 12 月 1 日单天）；`date:Monday` 同类；`date:十二月` → 37 正常 | `TryParseWeekday` / `TryParseMonthName` 只查 `CurrentCulture`（zh-CN 为“星期一/十二月”），英文名落到 `DateTime.TryParse` 退化成单日 |
| A10 | 官方别名/助记词缺失 | `under:`（`folder` 别名）；`kind:` 助记词见 2.6 | `under:spacesniffer` → 0；`kind:song`、`kind:film`、`kind:meetings`、`kind:email` → 0 | `MapProperty` 无 `under`；`TryParseKind` 缺 `song(s)`、`film(s)`、`contact(s)/person/people`、`email/mail/message(s)`、`im`、`meeting(s)/calendar/appointment`、`task(s)`、`note(s)`、`journal`、`favorites`、`feed`、`game(s)`、`playlist(s)`、`recordedtv/tv`、`history/webpage(s)`、`searchfolder/saved search`、`unknown` |
| A11 | 空值 `[]` / `[-]` | `System.Keywords:=[]`（无值）、`System.Photo.DateTaken:-[]`（有值）、`System.Kind:-[]` | 全部未实现（`size:=[]` 等返回 0） | 未解析 `[]` / `[-]` |
| A12 | 否定条件 + 目录容器语义 | `NOT ext:tsv` 应排除 tsv，Explorer 返回其余文件 | `NOT ext:tsv` → 37（9 个 tsv 仍在）；`NOT ext:rs` → 37（`fastscan.rs` 仍在） | `ScanView` 规则“目录自身匹配 → 整棵子树保留”；目录无扩展名使 `NOT ext:*` 对目录恒真 → `whole=1` 吞掉排除效果。`NOT (…)`、`name:-index` 同理 |

### B. 与官方文档不一致但属于设计取舍或超集（需确认是否保留）

| # | 项目 | 官方规范 | 当前实现 | 说明 |
|---|---|---|---|---|
| B1 | 默认字符串匹配 | 字符串属性默认 `$<`（词首匹配）；无属性词搜索“所有属性” | 默认不区分大小写**子串包含**，且只搜名称 | `name:port` 会命中 `report`；Explorer 实际对文件名较宽松，建议保留子串，仅记录差异 |
| B2 | `NOT` 与 `OR` 混用 | WDS 明确二者不能同查询混用 | 允许（如 `NOT (name:index OR ext:rs)`） | 更宽松，无害 |
| B3 | 关键字语言 | Win7+ 只认当前 UI 语言；英文标签仅英文系统生效 | 中英文关键字同时可用；`类型:` 映射 kind（与中文资源管理器一致）；英文 `type:` 映射 kind/扩展名 | 超集。`type:` 并非官方 AQS 关键字（官方只有 `System.ItemType`/`ItemTypeText`，值为“MP4 File”式描述文本），当前按“kind 回退扩展名”属自造扩展 |
| B4 | `path:` | WDS 表中与 `folder`/`under` 并列为文件夹别名 | 按完整路径子串匹配（`System.ItemPathDisplay`） | 语义不同：`path:x` 会命中任意层级路径含 x 的项 |
| B5 | `size:` 与目录 | 目录有 `System.Size`（文件夹大小） | `SizeNode` 对目录恒 false | 若放开会让 `size:<10KB` 命中所有小目录并整树保留，当前有意排除 |
| B6 | `kind:` 判定来源 | 注册表 `KindMap` 扩展名→Kind 映射 | 内置 `FileCategories` 扩展名表；`archive/code/model/data/other` 为自造类别 | 具体扩展名归类可能与本机 Explorer 不同（如 `.json`、`.xml`、`.ps1`） |
| B7 | 规范 `System.*` 与 `content:` | 全量属性系统 | 只支持 FileName/FileExtension/Kind/Size/DateModified/DateCreated/DateAccessed/ItemFolderNameDisplay/ItemPathDisplay/ItemType/ItemTypeText/Search.Contents；其余 `System.*` 与 `content:` 恒 false | 数据层无作者/标题/内容等元数据，属能力边界 |
| B8 | 相对日期边界 | 未规定月份所属年份、星期所属周、周起始日 | 月份按今年；星期按本周（起始日随区域设置，zh-CN 周一起） | 文档未明确 |
| B9 | 反向范围 | 未定义 | `size:10KB..1KB` 自动交换端点；日期不交换 | 细节差异 |
| B10 | 非官方扩展 | — | 无引号 `*`/`?` 整名通配符、`+` 前缀、`!=`、`extension`、`archive/code/model/data/other`、命名大小区间 `empty/tiny/small/medium/large/huge/gigantic` | 官方文档未列命名大小区间；保留作增强即可 |
| B11 | 目录容器语义 | AQS 只对单个项目求值 | 目录自身匹配 → 保留整棵子树；否则仅作容器 | DiskMap 可视化特有行为，非 AQS 内容（但需修 A12） |

### C. 已对齐的部分

- 大小写：`AND`/`OR`/`NOT` 必须大写，其余不区分；`or`/`and`/`not` 按普通词处理。
- `AND`/`OR` 同级从左到右结合（`a AND b OR c` = `(a AND b) OR c`）。
- 空格=AND、括号、`NOT`、`-` 前缀、`+` 前缀（非官方但无害）。
- 双引号短语与 `""` 转义（`"The ""blue"" team"`）。
- 比较运算符 `=` `>` `<` `>=` `<=` `<>` `!=` `≠`；`size:> 50` 比较符与数值间空格。
- `size:` 默认字节、`B/KB/MB/GB/TB/PB`（1024 进制）、范围 `a..b` 闭区间。
- 日期：`today` `yesterday` `tomorrow`、`this/last/past/next/coming` + `week|month|year`（含连写）、区间 `..`、`>`/`>=` 整天语义、ISO-8601 `T` 分隔与 `+08:00` 时区、`#Today` 规范相对日期。
- `kind:` 基础值 `everything/folder(s)/pics/videos/music/docs/text/spreadsheets/presentations/programs/link`（含中文值 `文件夹/视频/代码/图片` 等）。
- 中文属性名：`名称/文件名/扩展名/种类/类型/大小/修改日期/修改时间/日期/创建日期/创建时间/访问日期/访问时间/文件夹/路径`。
- 目录自身匹配整树保留（如 `kind:folder name:index` → `reverse\index` 整棵子树 5 个文件）。

## 4. 建议修复顺序

- **P0（明显错误，影响常用写法）**：A1、A2、A3、A7、A12。
- **P1（官方运算符/别名补全）**：A4、A5、A6、A8、A9、A10。
- **P2**：A11；B1、B2、B4 需要拍板是否收紧或改语义。

## 5. 修复状态（2026-12-21）

已按官方规范修复 A1–A12，并把 B1 默认匹配、B4 `path:` 别名对齐官方：

| 项 | 处理 |
|---|---|
| A1 属性值带引号 | 词法器记录引号在 token 内的起始位置，`name:"index"`、`ext:".py"`、`name:~<"ind"` 等正常解析；仅当引号从 token 首字符开始时才视为普通短语 |
| A2 属性后括号分组 | 新增属性作用域栈，`name:(index OR timeline)`、`size:(>1KB <100KB)`、`System.Kind:NOT (picture OR video)` 均把属性分发到组内每个裸词 |
| A3 `<>`/`!=`/`≠` | 修正 `MakeStringCondition` 分支，`name:<>index` 等恢复为“不等于” |
| A4 `~~`、`$=`/`$$` | 新增 `WordEqual`（按词顺序整段匹配），`~~`/`~=` 为包含，`$=`/`$$` 为整词相等 |
| A5 `≤`/`≥` | 大小与日期比较符均支持 |
| A6 属性值前 `=` | `ext:=`、`kind:=`、`System.FileExtension:=".py"` 均剥离 `=` |
| A7 双 NOT | 属性后的连续 `NOT`/`-`/`-值` 前缀合并为一次否定，双 NOT 不抵消 |
| A8 日期+空格时间 | 日期值后自动吞并时间 token；`H:mm` 按分钟区间、`H:mm:ss` 按秒处理；ISO-8601 带时区仍支持 |
| A9 英文星期/月份 | 除当前区域设置外同时识别英文全称/缩写（含 `Tues`/`Thur`/`Sept`） |
| A10 别名/助记词 | 新增 `under:` 与 `path:` 为 `folder` 别名；补全 System.Kind 全部助记词（song/film/contact/email/im/meeting/task/note/journal/favorite/feed/game/playlist/recordedtv/webhistory/searchfolder/unknown/attachment 等） |
| A11 空值 | 支持 `[]`/`[-]`（无值）与 `-[]`（有值）；未知 `System.*` 元数据视为无值 |
| A12 否定+目录容器 | `FilterSpec` 新增三值正向求值 `MatchesPositive`，`ScanView` 仅当目录被正向条件命中才整树保留；`NOT ext:tsv` 等排除条件不再被目录吞掉 |
| B1 默认匹配 | 字符串属性与裸词默认改为官方 `$<`（词首匹配，CJK 按逐字边界）；子串需写 `~=`/`~~` |
| B4 `path:` | 按 WDS 文件夹别名处理；完整路径匹配改用 `System.ItemPathDisplay:` 或中文 `路径:` |

仍属能力边界（无元数据来源）：B5 目录大小不参与 `size:` 过滤（避免整树误保留）、B6 `kind:` 使用内置扩展名表而非注册表 KindMap、B7 作者/标题/内容等元数据属性恒为空、B2 `NOT` 与 `OR` 混用保持宽松允许。`type:` 继续作为 kind 回退扩展名的扩展关键字保留。

## 6. 官方示例全覆盖回归（2026-12-21）

在 `E:\DiskMapFilterTest` 建立命令行自动化测试，逐条收录上述两份官方文档页面中出现的全部查询示例，并重建 50 个文件 / 14 个目录夹具（含 `last quarter.txt`、`MyDocuments`、`C++ Primer.txt`、`Microsoft Word.md`、`Micro Exe.txt`、`The blue team.txt`、2010/2002/2004/2021 日期文件、tomorrow/next week/next month/next year 相对日期文件）。共 552 条用例全部通过，其中 215 条对应官方示例（逐条清单见 `E:\DiskMapFilterTest\OFFICIAL_EXAMPLES.md`）。

由官方示例直接推动的 3 项实现补充：

| 项 | 处理 |
|---|---|
| `System.FileCount` | 新增 `FileCountNode` 与 `ParseFileCountCondition`，支持整数比较/区间（目录为子树文件数，文件为 1） |
| 存储域 | `store:` 与 `System.Search.Store:` 支持 `file`/`files`（等价文件系统存储域，命中所有项）；`mapi`/`oe`/`csc`/`outlook`/`notes` 等非文件存储域恒为空 |
| `$<` 多词 | `WordStartsWith` 改为按词序逐词作词首匹配，`$<"Micro Exe"` 与官方 a word starting with micro, followed by a word starting with exe 一致 |

仍属能力边界：`author`/`title`/`subject`/`from`/`is:`/`datetaken` 等依赖文件元数据的属性固定为空集；`System.DateAcquired`、`System.Message.*` 等非文件系统属性恒为空。官方示例中的 `SystemDateModified 10/15/2002 19:00` 为原文缺少冒号的笔误，已另用 `System.DateModified:10/15/2002 19:00` 验证命中。
