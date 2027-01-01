# Android 1.0（235）构建与核对

源码覆盖标准版与 Deluxe CE 的共同代码及六处版别差异。先用原始检出目录做校验，再在独立副本中构建。下列命令以 macOS、POSIX sh、Python 3.11 以上为例。完整构建需要下文列出的外部输入，本次只对纯文本范围做了验证。

## 离线自检

在检出目录根执行。PIN 填从可信提交或独立发布记录核实的 SOURCE-SHA256.txt 摘要。仓库内部的文件相互校验只能证明一致性。

```sh
set -eu
: "${PIN:?Set the independently verified SHA-256 of SOURCE-SHA256.txt}"
python3 -I -B check_source.py "$PIN"
python3 -I -B prepare_source.py "$PIN"
python3 -I -B packaging/nukehour_version.py check
python3 -B -m unittest discover -s android/tests -p test_gles3_feature_contract.py
python3 -B -m unittest \
  packaging.tests.test_save_compatibility_gate \
  packaging.tests.test_mobile_memory_startup \
  packaging.tests.test_android_local_session_lifecycle \
  packaging.tests.test_android_document_picker \
  packaging.tests.test_android_save_share \
  packaging.tests.test_android_snapshot_safety \
  packaging.tests.test_android_ios_settings_parity \
  packaging.tests.test_android_import_only_sequences \
  packaging.tests.test_android_reviewed_actor_assets \
  packaging.tests.test_android_settings_panel_routing \
  packaging.tests.test_android_shared_panel_rendering \
  packaging.tests.test_android_resource_release_gate \
  packaging.tests.test_network_payload_gate \
  packaging.tests.test_resource_dependencies \
  packaging.tests.test_hd_production_gate
```

存档浏览器的跨平台素材用例需要七张图和额外的 macOS 清单。没有这些输入时可单独核对以下三项。其余测试保留原语义和运行条件。

```sh
python3 -B -m unittest \
  packaging.tests.test_ingame_save_browser.IngameSaveBrowserTests.test_first_save_is_listed_without_preexisting_save_directory \
  packaging.tests.test_ingame_save_browser.IngameSaveBrowserTests.test_load_menu_opens_without_local_slots_and_preserves_session_guards \
  packaging.tests.test_ingame_save_browser.IngameSaveBrowserTests.test_load_validates_before_replacing_the_session
```

## 构建环境

- 使用 `$HOME/.dotnet/dotnet` 下的 .NET 8 SDK 和 Android 工作负载。共享引擎和桌面测试用 net6.0，需匹配的目标包及测试运行时。打包脚本的测试允许 LatestMajor。验证器和存档检查工具用 net8.0。`build-inputs.json` 逐项目列出显式文件引用、直接 NuGet 声明与版本，含条件项。它没有锁定传递依赖，也没有替代 MSBuild 求值。
- Android arm64-v8a、OpenGL ES 3.0、最低 API 24、目标 API 34。安装 SDK Platform 34、Build Tools 35.0.0 与 36.0.0、NDK 28.2.13676358、JDK 17、CMake 和本机 C 工具链。视频编译脚本固定使用 NDK 的 darwin-x86_64 工具目录，其他主机须适配对应的主机工具路径。
- 需 Python 3.11 以上、Pillow、本机 liblz4、shasum、tar、curl、.NET 的 NuGet 依赖。若系统无法发现 LZ4，可设置 `NUKEHOUR_LZ4_LIBRARY` 指向自行验证的动态库。网络依赖应从官方渠道核验签名或摘要，优先预置可信缓存。
- SDL2 2.30.10 与 FreeType 2.13.3 分别来自 SDL 官网发布仓库和 FreeType Savannah。详见 `android/scripts/build-native-libs.sh`。原脚本支持已解包的 `artifacts/android-poc/third_party/SDL2-2.30.10` 和 `freetype-2.13.3`，目录缺失时会尝试联网下载，脚本本身没有校验上游下载摘要。请先核对官方发行包并在该位置预置源码。
- 非 Windows 测试构建复制 `engine/OpenRA.Platforms.Default/OpenRA.Platforms.Default.dll.config`。这是 FreeType 运行库映射文本。Android 平台层单独编入共享 C# 文件，另外依赖 `ios/SDL2-CS/src/SDL2.cs`。

## 独立副本和停用序列

`prepare_source.py` 不传目标仅校验。提供新目录时只复制 3,149 个来源文件，不复制仓库元数据、额外文件或本目录的校验辅助文件。拒绝已存在的目标。完成时回读每个文件，唯一区别是副本中 `packaging/android/clean_runtime_assets.py` 的序列暂存循环。

旧脚本同时读取 `production-cameos-hd.yaml` 和 `production-cameos-large.yaml`。两个批准清单均拒绝后者，模组没有加载它，发行运行清单也没有它。适配仅把循环改为 `for sequence_name in ('production-cameos-hd.yaml',):`。脚本逐项验证这些前提和 HD 覆盖文件摘要，任一条件变化就中止。保留 HD、宽版、导入回退、所有单元检查及图标许可审计。既有 large 标识对应的有效图标仍由其他序列提供。不要创建空的 Large 文件，不要开启被拒绝的资源。`packaging/refresh_ios_public_manifest.py` 用于另行维护 iOS 清单，Android 构建不执行它。

```sh
: "${BUILD_PARENT:?Set an existing absolute writable build parent outside the checkout}"
: "${ANDROID_HOME:?Set the Android SDK path}"
: "${JAVA_HOME:?Set the JDK 17 path}"
export ANDROID_HOME JAVA_HOME DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$JAVA_HOME/bin:$PATH"
export NDK_DIR="$ANDROID_HOME/ndk/28.2.13676358"
export ANDROID_NDK_HOME="$NDK_DIR" DOTNET_PROCESSOR_COUNT=2
export PYTHONDONTWRITEBYTECODE=1
export NUKEHOUR_ANDROID_EXPORT_DIR="$BUILD_PARENT/output-standard"
python3 -I -B prepare_source.py "$PIN" "$BUILD_PARENT/source-standard"
cd "$BUILD_PARENT/source-standard"
```

## 外部输入与构建

两个版本实际运行清单各 2,664 项，收录 382 项许可文本，另外 2,282 项涉及图像、动画、字体、视频、声音、数据库和其他二进制数据。还缺独立的 `android/OpenRA.Android/Resources/mipmap-nodpi/nuke_hour.png`、三个需编译的原生库及部分源图。`packaging/ios/public_clean_manifest.json`、`packaging/public-content-manifest.json`、`docs/legal/public-bits-provenance.json` 与两套角色来源台账记录批准范围。不提供未授权的资源、零售测试数据和发行签名配置。文本清单中的资源摘要不能用于推定使用权。

使用合法的匹配输入，按 `packaging/android/clean_runtime_assets.py` 的 `source_for` 规则在副本提供数据。共享引擎内容位于 `engine`，项目内容位于 `mods/ra2`，东亚署名从 `ios/OpenRA.iOS` 读取。缺少图片时 `CheckExistingUnitInventory` 在 CoreCompile 前就会终止。自行替换美术时还需重新核实许可、清单和相应测试，构建结果将有差异。用户通过游戏内导入获得的原版素材不能用于填充发行包。

下面的命令在预置上述输入后运行。分别准备两个全新的输出路径。原生依赖脚本最多四个 CMake 任务，另一路打包为两路 MSBuild。请顺序执行。原打包入口含有时限和日志。

```sh
test ! -e "$NUKEHOUR_ANDROID_EXPORT_DIR"
mkdir -p "$NUKEHOUR_ANDROID_EXPORT_DIR"
python3 -B packaging/android/run_bounded.py --seconds 1800 \
  --log "$NUKEHOUR_ANDROID_EXPORT_DIR/native-deps.log" -- sh android/scripts/build-native-libs.sh
sh packaging/android/build-public-clean.sh
```

正式入口先运行测试和原生视频编译，再执行 `clean_runtime_assets.py prepare`。资产清单、引擎输出路径与 ARM64 签名目标的核心命令如下，供排查使用。不要在入口执行后重复打包。

```sh
OUT="$NUKEHOUR_ANDROID_EXPORT_DIR"
python3 -B packaging/android/clean_runtime_assets.py prepare --out "$OUT" \
  --shared-manifest "$PWD/packaging/ios/public_clean_manifest.json"
"$DOTNET_ROOT/dotnet" build android/OpenRA.Android/OpenRA.Android.csproj \
  -c Release -t:SignAndroidPackage -m:2 -nodeReuse:false -p:UseSharedCompilation=false \
  -p:PublicClean=true "-p:NukeHourAndroidAssetsProps=$OUT/runtime-assets.props" \
  "-p:BaseOutputPath=$OUT/build/" "-p:NukeHourEngineOutputPath=$OUT/engine-bin/" \
  '-p:DefaultItemExcludes=**/obj/**' "-p:AndroidSdkDirectory=$ANDROID_HOME/" -p:RunAOTCompilation=false
```

新构建只适用自己的测试签名。不要覆盖已有安装或使用生产密钥。完整入口继续执行 APK 白名单、存档结构、MiniYaml、安装包界面、签名、程序集和 16 KiB 对齐检查。缺少合法输入或任一检查失败时停止。原生像素测试可在具备编译器的主机上单独运行，使用 `packaging/android/run_bounded.py` 传入倒计时和线程上限。`android/native/tests/bitmap-pixels-test.c` 与 `android/native/bitmap-pixels.c` 配套，视频测试见 `packaging/tests/test_android_video_native_pixels.py`。

## 版别与兼容性

`edition-changes.json` 记录六份发行源码的公开前后摘要。`check_source.py` 在内存中读取 `packaging/android/prepare_vip_candidate.py` 的替换列表核对两版，排除存档结构和联机输入变化。正式 Deluxe CE 派生流程使用已通过六地形检查的标准版证明目录，其内须有 `source` 和真实的 `verification-complete.json`，并且对应签名 APK 仍可校验。构建脚本本身不生成这份证明。仅具备这些条件时可在支持克隆复制的 macOS 文件系统执行以下命令。

```sh
: "${VERIFIED_STANDARD:?Set the verified Standard release directory}"
python3 -B packaging/android/prepare_vip_candidate.py \
  --standard-release "$VERIFIED_STANDARD" --out "$BUILD_PARENT/deluxe"
cd "$BUILD_PARENT/deluxe/source"
export NUKEHOUR_ANDROID_EXPORT_DIR="$BUILD_PARENT/output-deluxe"
test ! -e "$NUKEHOUR_ANDROID_EXPORT_DIR"
sh packaging/android/build-public-clean.sh
```

不应制造验收记录或关闭任何资源校验。新签名、不同依赖或素材会改变输出摘要。本次未从纯文本交付物重新生成 APK，未据此确认设备安装、性能、用户交付或渠道状态。
