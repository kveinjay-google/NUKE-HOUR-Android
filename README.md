# NUKE HOUR Android 1.0（235）发行源码

本目录记录标准版与 Deluxe CE 的源码及可核验差异。详见 [构建与核对](BUILD.md)。尚未从这个纯文本目录重建完整 APK。构建回执和签名包摘要不能证明已通过真机验收、交付或公开发布。

## 离线核对

在未修改的检出目录中，用 Python 3.11 或更新版本运行以下命令。

```sh
python3 -I -B check_source.py
```

可将外部取得的清单 SHA-256 作为最后一个参数。脚本核对文件集合、清单摘要、源文件身份、版别差异、存档与联机规则。独立确认来源时须另行核对清单摘要和来源提交。仅凭目录内的自校验结果不能验证发布者身份。

- `SOURCE-ORIGIN.json` 记录两份冻结源码索引、构建回执、APK 摘要及逐文件出处。两版都保留 233 的 257 项联机输入。
- `public-text-licenses.json` 包括 378 项常规文本、生产图标恢复 TSV、版本记录及两项署名，共 382 项。六处打包转换分别记录输入和最终 APK 文本的摘要。高清图标序列采用已审核的公开输入。
- `edition-changes.json` 记录六处版别变更。核对程序从 `packaging/android/prepare_vip_candidate.py` 读取声明式替换并在内存中验证结果。标准版使用 `com.openra.android.personal`，豪华版使用 `com.nukehour.android.vip`。两版使用相同的联机规则、资源和存档结构。
- `engine/OpenRA.Game/Network` 中的 `LocalSavePreflight.cs` 与 `SaveDirectory.cs` 负责本机存档前置检查及目录处理。快照结构见 `engine/OpenRA.Mods.Common/Saves/snapshot-schema-v1.json`，涉及 2,353 个类型、1,518 个回调和 558 个资源类型。四份历史基线保留在 `packaging/save-snapshot-baselines`。旧版客户端读取新版分页大档尚无保证，测试时请保留旧档并另存新槽。

## 构建入口和依赖

1. 入口为 `android/OpenRA.Android/OpenRA.Android.csproj`，使用 .NET 8 Android 工作负载、ARM64、Android API 24 至目标 API 34。需要 Android SDK、Build Tools 35.0.0 和 36.0.0、JDK 17、CMake、NuGet、Python 与 Pillow。配置 `ANDROID_HOME` 及 `JAVA_HOME`，并按项目需求提供本地 .NET SDK。
2. `android/scripts/build-native-libs.sh` 和 `android/scripts/build-video-pixels.sh` 记录 SDL 2.30.10、FreeType 2.13.3 及原生像素转换库的构建流程。使用 Android NDK 28.2.13676358 或配置 `ANDROID_NDK_HOME`。Java 和 C# 平台接口分别位于 Android 宿主、平台目录和共享 SDL 绑定。
3. `packaging/android/build-public-clean.sh` 是正式打包和审计入口。已保留该入口调用的 14 个 Python 测试模块、引擎测试项目、共享许可清单和资源来源核验代码。测试项目含网络、账号等模拟输入，不需要用户账号。部分涉及零售数据的测试夹具未收录。完整构建还需要合法的非代码资源、原生库、签名配置及匹配的资源输入。请保留全部资源门禁。
4. 原始发行脚本引用已停用的 `production-cameos-large.yaml` 中间文件。原清单将此项标为不可公开且排除打包，本目录没有收录该文件或相应素材。使用 `prepare_source.py` 在新副本中排除该读取，保留原始脚本与所有入包检查。具体条件、依赖及外部输入见 [构建说明](BUILD.md) 和 `build-inputs.json`。
5. 七个构建工具改用环境变量、通用路径或项目输出目录。APK 检查测试通过 `NUKEHOUR_ANDROID_AUDIT_APK` 指定包路径。两份共享清单移除内部审核字段，未批准的条目只保留路径与拒绝标记。两版代码都采用相同的处理。

项目不分发商业游戏素材。首次运行时可从资源管理中的导入游戏入口，选择自己合法持有的原版文件。正式签名材料、设备与用户资料、会员下载地址、二进制资源和缓存均未收录。

## 许可与署名

详见 `LICENSE`、`engine/COPYING`、`engine/AUTHORS`、`mods/ra2/AUTHORS`、两端的许可目录和 Java 目录下的 NanoHTTPD 与 SDL 声明。适用 GNU GPL 第 3 版的修改按对应许可提供。字体、表情、原生库等各自适用相关许可。Twemoji 署名沿用 233 已核准文本，已对照本次清单核验。清单中的文件名及摘要不授予素材再分发权。项目与 Electronic Arts 无隶属关系，未获其背书。
