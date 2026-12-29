# NUKE HOUR · Android 1.0（233）

这份纯文本快照以标准版为主，收录游戏引擎、Android 宿主、联机规则、存档修复、原生接口、构建脚本和豪华版变更。可用它阅读实现和核验两个版本的差异。完整安装包还需要另行准备资源、依赖、测试和签名配置。

## 离线核验

在未修改的检出目录中，用 Python 3.11 或更新版本运行以下命令。

~~~sh
python3 -B check_source.py
~~~

校验器核对文件清单、版本、许可、378 份运行时文本、存档结构、257 项联机输入和 6 份豪华版变更。它只读取本地文件，不调用构建或安装工具。SOURCE-SHA256.txt 列出除自身以外的全部文件。核验发行身份时请同时核对仓库提交。

存档相关实现位于 engine/OpenRA.Game/Saves、engine/OpenRA.Game/Network 和 engine/OpenRA.Mods.Common/Saves。当前结构包含 2,318 个类型、1,487 个回调和 558 个资源类型，与 packaging/save-snapshot-baselines 中的 v1-mac25-ios232.json 逐字节一致。其余三份历史基线供兼容性比较。结构一致只能证明字段契约相同，具体战局还需单独回归测试。

## 标准版与 Deluxe CE

标准版使用 com.openra.android.personal。Deluxe CE 使用 com.nukehour.android.vip。packaging/android/prepare_vip_candidate.py 的 replacements 定义了两版的全部源码替换，涉及应用名与包名、更新渠道与页面定位、包名测试、签名包文件名及测试筛选。edition-changes.json 给出公开源码转换前后的 SHA-256。校验器会在内存中复算这些替换，不需要提供发行包或运行候选版生成脚本。

这些变更不改动联机规则输入或存档结构。候选版生成脚本本身还依赖标准版验收记录及安装包。源码不含会员下载地址、授权凭据、账号、签名或设备资料。

## 代码与构建入口

* android/OpenRA.Android/OpenRA.Android.csproj 面向 .NET 8 Android 工作负载和 ARM64，最低 API 24，目标 API 34。项目使用 Android Build Tools 35.0.0，打包检查调用 36.0.0 的工具。还需要 JDK 17、Python、CMake、NuGet 依赖及相应的 Android SDK。请设置 ANDROID_HOME 和 JAVA_HOME。
* android/OpenRA.Platforms.Android、android/SDL2-CS、ios/SDL2-CS 和 Java 源码提供平台适配。android/scripts/build-native-libs.sh 从上游取得 SDL 2.30.10 与 FreeType 2.13.3。android/scripts/build-video-pixels.sh 通过 macOS 上的 NDK 28.2.13676358 或 ANDROID_NDK_HOME 指定的 NDK 编译像素转换库。预编译库和各工具链需自行准备。
* packaging/android/build-public-clean.sh 展示发行构建与检查入口。发布流程还依赖完整测试工程、经核准的资源及白名单、构建输出和私有签名环境。这里只附了部分测试源码。未经核准的资源、商业游戏文件、字体、图片、视频、音乐、二进制库、完整内部清单和个人配置均未附带。仅凭本目录无法重建完整 APK，请保留项目内的资源与签名检查。

## 公开范围与署名

2026 年 12 月 29 日整理本快照。SOURCE-ORIGIN.json 记录原始清单摘要与七个构建工具的调整。工具改用环境变量或通用库名，存档校验缓存存放在项目输出目录，移除了本机 SDK 备用路径与无关的设备安装辅助代码。两版使用相同的调整。

public-text-licenses.json 记录文本来源许可、公开输入摘要与发布时摘要。其中六项在打包时经过界面筛选或导入资源适配。高清图标序列使用公开审核通过的输入，安装时所需的原版素材由用户自行从合法副本导入。Twemoji 署名取自已发布的 macOS 1.0.25 源码归档，已对照共享许可清单核验。其他平台目录仅含共享绑定、来源说明和配置。

请参阅 LICENSE、engine/COPYING、engine/AUTHORS、mods/ra2/AUTHORS、android/OpenRA.Android/Assets/licenses、Java 目录下的 SDL 与 NanoHTTPD 声明，以及各源文件的版权说明。适用 GNU GPL 第 3 版的修改按对应许可提供。字体、表情、第三方库和资源分别适用其各自许可。清单中的路径和摘要不授予素材再分发权。项目与 Electronic Arts 无隶属关系，未获其背书。
