# 贴图识字（PinOCR）

**截图识字 & 贴图批注 & 自动成PDF**

Windows 上的截图贴图小工具：**框选一块屏幕 → 贴成置顶小图 → 右键识别文字 / 圈画批注**。
识别结果落在图片原位（不另开窗口），批注可撤销、可复制、可另存。

单文件绿色版，**不联网、不上传图片**；贴图右键可按次选 Windows 自带 OCR（快）或外置本地 PaddleOCR V5（准），找不到 Paddle 组件时自动回退 Windows OCR。

## 下载

双击即用（Windows 10/11 x64，无需安装 .NET）：

- 最新版：[Releases · latest](https://github.com/WJieson123/PinOCR/releases/latest)
- **精简外置版**：`PinOCR.exe`，约 72MB，单文件自包含；只用 Windows 自带 OCR 时下这个即可
- **内嵌版**：`PinOCR-embedded.exe`，约 224MB，Paddle 运行时已打进单文件，免下插件、拷到哪都能用
- **PaddleOCR.zip**（可选）：外置 PaddleOCR V5 运行时与模型，挂在固定的 [paddle-plugin 发布页](https://github.com/WJieson123/PinOCR/releases/download/paddle-plugin/PaddleOCR.zip)，独立于版本 Release，后续不再随新版重复上传
- 使用文档：`Usage-zhCN.md`

### PaddleOCR 安装（可选，仅精简外置版需要）

1. 从上面的固定地址下载 `PaddleOCR.zip`，放到 `PinOCR.exe` 同级目录；
2. 首次在贴图右键选「Paddle 内核（准）」时，程序自动把 zip 解压到同级 `PaddleOCR` 文件夹再加载；
3. 也可以在「快捷键与设置 → 文字识别 → Paddle 组件目录」里指定已解压的组件位置；设置窗口里还有「下载 Paddle 插件」入口。没放组件或加载失败时，弹窗提示并自动回退 Windows 自带 OCR。

exe 未做代码签名，首次运行若被 SmartScreen 拦下，选「更多信息 → 仍要运行」。

## 功能

| 功能 | 说明 |
| --- | --- |
| 框选贴图 | 全屏冻结后拖出矩形，松手即贴在原位置、原尺寸，置顶显示 |
| 贴剪贴板图片 | `F3` 先把图贴成**待确认**：四周虚线框 + 图片下方确认条，滚轮调不透明度（10%~100%，一格 5%），**右键**选 100/80/60/40/20%，**鼠标中键或点「确认贴图」**落定 —— 按当前透明度贴到屏幕并复制到剪贴板；`Esc` / 双击 /「取消」这张不贴、剪贴板不动 |
| 悬停 / 双击 | 鼠标移到贴图上显示边框，双击关闭该贴图；刚贴上去时四周蓝边亮 1 秒后淡出，一眼看到图贴在哪 |
| 原位识字 | 贴图右键 →「Windows 内核，快」或「Paddle 内核，准」；识别结果按原图位置排版，单击选一个字、拖动连续选字（可跨行）、`Ctrl+A` / `Ctrl+C` |
| 开机自启动 | 默认开机自动启动；可在「快捷键与设置」里关掉（只写当前用户注册表 Run 键，不要管理员权限） |
| 调整透明度 | 已贴好的图：右键 →「调整透明度（滚轮）」，图片下方确认条重新出现（按钮是「完成」），滚轮调、中键 /「完成」/ `Esc` / 右键 收工；只影响显示，复制、另存、识别、批注都用原像素 |
| 批注 | 矩形、椭圆、**实心矩形、实心椭圆**、箭头、画笔、荧光笔、马赛克、文字、橡皮、**背景擦**共 11 种；**12 个常用色（含白/黑/灰）+ 彩虹块自定义颜色（十六进制 / RGB 混色 / 不透明度）**；工具栏在图片外侧不遮挡；线型/箭头下拉选择；滚轮只在有可调对象时改线宽或字号 |
| 异形 / 透明贴图 | 批注里「背擦」（`B` 键）抹过的地方变透明（alpha=0，边缘 1px 羽化），擦掉背景就是一整张异形贴图；鼠标处有笔头光圈、滚轮调笔头（6~320 px）、`Ctrl+Z` 按笔撤销；**透明处默认点得穿**（点下去落到下面的窗口）；复制同时放位图与 PNG 保 alpha，另存 PNG 保透明（JPG 会白底）；透明 PNG 贴进来直接透出桌面 |
| 滚动截图 | 贴图上右键 →「滚动截图」，原来是长内容一屏滚不完时：选区框内的滚轮直接交给下面的软件，右边预览实时拼接变长，最后确认贴图 / 保存 PNG / 取消 |
| 自动截图（定时） | 贴图上右键 →「自动定时截图」：**只拍这张图覆盖的那块区域**（不拍全屏），按设置的间隔连拍 N 张存成 PNG（默认 1 秒一张、10 张，存软件所在文件夹）；区域外侧小牌子显示进度、可随时停 |
| 图片批量生成 PDF | 托盘右键 →「快捷键与设置」→「定时自动截图 / 自动点击截图」卡片 →「图片批量生成 PDF…」：把该文件夹（就是自动截图的保存目录，可改）里的 png/jpg/bmp/gif/tif 按文件名顺序合成 **all-年月日_时分秒.pdf**，一图一页，仍放同一文件夹；自写 PDF 写入器，不依赖外部程序、不联网 |
| 自动截图（点击） | 贴图上右键 →「自动点击截图」→ **鼠标停在要点的位置按一下滚轮**选定点击点（**可以点截图区域外**的按钮，中键会被吞掉不会触发页面自动滚动），之后每轮"点一下 → 等页面刷新 → 拍一张"，**先拍一张点击前的**，再点 N 次各拍一张（共 N+1 张；默认点 10 次、点后等 700 ms）；选点时按 Esc 取消，结束时鼠标自动归位 |
| 快捷键 | 默认截图 `F1`、贴剪贴板图片 `F3`、识别剪贴板图片 `F4`，全部可在「快捷键设置」里手动改 |
| 截图后行为 | 可选择截完直接贴到屏幕（默认）或只复制到剪贴板不贴屏，方便直接粘到别的软件 |
| 新手模式 | 默认开启，显示操作提示；关掉后提示不再弹、界面更干净（报错提示仍会显示） |
| 使用说明 | 应用内独立窗口，分区 + 表格排版：三步上手 / 快捷键 / 截图之后 / 贴图窗口 / 批注工具 / 文字识别 |
| 托盘常驻 | 托盘菜单含三项功能（截图 / 贴图 / 识别）、两个开关、「快捷键与设置…」、使用说明、关于、退出 |

## 运行要求

- Windows 10 2004（10.0.19041）或更高，x64
- 无需安装 .NET 运行时（发布版是自包含单文件 exe）
- 选 Windows 自带 OCR 时，需要系统已安装中文 OCR 语言包（多数中文版 Windows 自带；精简版系统需在「设置 → 语言 → 中文 → 可选功能」补装）；选 PaddleOCR V5 时模型在外置 `PaddleOCR` 包里，不依赖系统语言包

## 从源码构建

需要 .NET SDK 9.0 或更高：

```powershell
git clone https://github.com/WJieson123/PinOCR.git
cd PinOCR
# 精简外置版（单文件 exe，不含 Paddle，约 72MB）
dotnet publish PinOCR.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -p:EmbedPaddle=false -o <输出目录>

# 内嵌版（把 Paddle 运行时 zip 打进单文件，约 224MB）
dotnet publish PinOCR.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -p:EmbedPaddle=true -o <输出目录>
```

外置 Paddle 组件（框架依赖，复用主程序运行时）：

```powershell
cd PaddlePlugin
dotnet publish PaddlePlugin.csproj -c Release -r win-x64 --no-self-contained `
  -o <临时目录>\PaddleOCR
# 去掉其中的 Microsoft.Windows.SDK.NET.dll / WinRT.Runtime.dll / *.pdb，再把整个 PaddleOCR 文件夹打成 PaddleOCR.zip
```

精简外置版只放 `PinOCR.exe`；内嵌版只放 `PinOCR-embedded.exe`；外置插件 `PaddleOCR.zip` 挂在固定的 paddle-plugin 发布上，不随版本 Release 重复打包。Paddle 外置组件由 `PaddlePlugin/` 工程单独发布。

## 许可

本项目采用**作者自定义许可**（不是 OSI 认可的开源许可，GitHub 会显示为 `Other`），全文见 [LICENSE](LICENSE)。要点：

- **个人、公司/组织内部使用免费，不设期限、不限台数人数、无需授权**；
- **商业使用：发布后 5 年内（至 2031-12-23）免费**；自 2031-12-24 起商用需事先取得作者书面许可；
- 允许修改并**闭源发布**，只需标注“基于贴图识字（PinOCR）修改”；
- 始终禁止：把软件本体当独立商品卖、付费分发/捆绑/预装、用作者名义背书；
- 软件按“现状”提供，不附带担保。

## 隐私

- 不联网、不收集任何数据、不做统计上报；
- 截图与识别全部在本机完成（`Windows.Media.Ocr` 或外置 PaddleOCR V5），图片不会离开你的电脑；
- 配置只写在本机 `%APPDATA%\PinOCR\settings.ini`。

## 说明与免责

- 本项目为独立实现，与 Snipaste、微信、钉钉等任何第三方软件**无关联**，未使用其代码、图标或商标；交互习惯参考常见截图工具，仅为使用体验上的通用做法。
- 本项目不是官方产品，作者不对使用后果承担责任，重要场景请自行备份与评估。

## 第三方组件

见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。主程序只打包 MIT 许可的 .NET 运行时；Apache-2.0 许可的 PaddleOCR / OpenCvSharp 原生运行时与本地模型放在外置 `PaddleOCR.zip`，不进入主 exe。

## 联系

作者：WJieson　邮箱：WJieson@163.com（商用授权、问题反馈均可用此邮箱）












