# 贴图识字（PinOCR）

Windows 上的截图贴图小工具：**框选一块屏幕 → 贴成置顶小图 → 右键识别文字 / 圈画批注**。
识别结果落在图片原位（不另开窗口），批注可撤销、可复制、可另存。

单文件绿色版，**不联网、不上传图片**，文字识别走 Windows 自带的本地 OCR 引擎。

## 下载

直接下绿色版，双击即用（Windows 10/11 x64，无需安装 .NET）：

- 最新版：[Releases · v1.0.7](https://github.com/WJieson123/PinOCR/releases/latest)
- 直链：[PinOCR.exe](https://github.com/WJieson123/PinOCR/releases/download/v1.0.7/PinOCR.exe)（75,508,121 B）
- 校验：`SHA256 0314373660a1af84f6673960273f442c76732c3b9f3cc6f42092202067aecf50`
- 使用文档：[Usage-zhCN.md](https://github.com/WJieson123/PinOCR/releases/download/v1.0.7/Usage-zhCN.md)

exe 未做代码签名，首次运行若被 SmartScreen 拦下，选「更多信息 → 仍要运行」。

## 功能

| 功能 | 说明 |
| --- | --- |
| 框选贴图 | 全屏冻结后拖出矩形，松手即贴在原位置、原尺寸，置顶显示 |
| 悬停 / 双击 | 鼠标移到贴图上显示边框，双击关闭该贴图；刚贴上去时四周蓝边亮 1 秒后淡出，一眼看到图贴在哪 |
| 原位识字 | 贴图上右键 → 识别文字；识别结果按原图位置排版，可拖选、单击选行、`Ctrl+A` / `Ctrl+C` |
| 批注 | 矩形、椭圆、**实心矩形、实心椭圆**、箭头、画笔、荧光笔、马赛克、文字共 10 种；**12 个常用色（含白/黑/灰）+ 彩虹块自定义颜色（十六进制 / RGB 混色 / 不透明度）**；工具栏在图片外侧不遮挡；线型/箭头下拉选择；滚轮只在有可调对象时改线宽或字号 |
| 快捷键 | 默认截图 `F1`、贴剪贴板图片 `F3`、识别剪贴板图片 `F4`，全部可在「快捷键设置」里手动改 |
| 截图后行为 | 可选择截完直接贴到屏幕（默认）或只复制到剪贴板不贴屏，方便直接粘到别的软件 |
| 新手模式 | 默认开启，显示操作提示；关掉后提示不再弹、界面更干净（报错提示仍会显示） |
| 使用说明 | 应用内独立窗口，分区 + 表格排版：三步上手 / 快捷键 / 截图之后 / 贴图窗口 / 批注工具 / 文字识别 |
| 托盘常驻 | 托盘菜单含三项功能、两个开关、「快捷键与设置…」、使用说明、关于、退出 |

## 运行要求

- Windows 10 2004（10.0.19041）或更高，x64
- 无需安装 .NET 运行时（发布版是自包含单文件 exe）
- 文字识别需要系统已安装中文 OCR 语言包（多数中文版 Windows 自带；精简版系统需在「设置 → 语言 → 中文 → 可选功能」补装）

## 从源码构建

需要 .NET SDK 9.0 或更高：

```powershell
git clone https://github.com/WJieson123/PinOCR.git
cd PinOCR
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o ..\贴图识字
```

产物为 `..\贴图识字\PinOCR.exe`（约 72 MB，自包含单文件）。

## 许可

本项目采用**作者自定义许可**（不是 OSI 认可的开源许可，GitHub 会显示为 `Other`），全文见 [LICENSE](LICENSE)。要点：

- **个人、公司/组织内部使用免费，不设期限、不限台数人数、无需授权**；
- **商业使用：发布后 5 年内（至 2031-12-23）免费**；自 2031-12-24 起商用需事先取得作者书面许可；
- 允许修改并**闭源发布**，只需标注“基于贴图识字（PinOCR）修改”；
- 始终禁止：把软件本体当独立商品卖、付费分发/捆绑/预装、用作者名义背书；
- 软件按“现状”提供，不附带担保。

## 隐私

- 不联网、不收集任何数据、不做统计上报；
- 截图与识别全部在本机完成（`Windows.Media.Ocr`），图片不会离开你的电脑；
- 配置只写在本机 `%APPDATA%\PinOCR\settings.ini`。

## 说明与免责

- 本项目为独立实现，与 Snipaste、微信、钉钉等任何第三方软件**无关联**，未使用其代码、图标或商标；交互习惯参考常见截图工具，仅为使用体验上的通用做法。
- 本项目不是官方产品，作者不对使用后果承担责任，重要场景请自行备份与评估。

## 第三方组件

见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。简言之：仅打包了 MIT 许可的 .NET 运行时，未引入其它第三方库。

## 联系

作者：WJieson　邮箱：WJieson@163.com（商用授权、问题反馈均可用此邮箱）

