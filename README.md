# Dot 怎么连不上 Codex？电脑明明在线，却读不到本地会话

问 Dot 能不能连上电脑，它说能。再让它查一下最近的 Codex 会话，就一直没下文了，有时连个报错都没有。

如果你平时开着本机代理，可以试试**彻底退出 ChatGPT 桌面端，重开时让它走系统代理**。

每次开 ChatGPT 都要敲命令挺麻烦的，所以把这一步做成了启动器。[macOS](#macos) 和 [Windows](#windows) 都能用。

[English quick start](#english-quick-start)

## 怎么用

如果 Dot 连电脑都找不到，先按 [官方说明](https://learn.chatgpt.com/docs/dots/computers-and-apps) 把电脑加到 Dot 里。即使开了 Codex 远程控制，也得单独给 Dot 授权。

如果电脑已经连上，Dot 却一查本地会话就超时，先确认系统的 HTTPS 代理指向本机正在运行的代理软件。启动器本身不提供代理服务。

在仓库页点 **Code → Download ZIP**，把整个压缩包解压出来。下面的脚本只用跑一次，以后双击生成的启动器就行。

### macOS

1. 确认 ChatGPT 装在 `/Applications/ChatGPT.app`。打开 [macOS](macOS/) 文件夹，双击 `build.command`，旁边会多出一个 **Dot Codex.app**。
2. 保存手头的工作，切到 ChatGPT，按 **⌘Q** 退出。
3. 双击 **Dot Codex.app**。用得顺手的话，把它拖进 Dock 就行。

如果 `build.command` 没有执行权限，先看过 [脚本](macOS/build.command)，再打开终端，输入 `/bin/zsh -f`，加一个空格，把脚本拖进终端，按回车。

### Windows

1. 打开 [Windows](Windows/) 文件夹，双击 `build.cmd`，旁边会生成 **DotProxy.exe**。Windows 10 / 11 需要 .NET Framework 4.7.2 或更高版本，不用装 Visual Studio。
2. 保存工作，从系统托盘退出 ChatGPT。只点窗口右上角的 ×，它可能还在后台跑。
3. 双击 **DotProxy.exe**。如果 ChatGPT 还在运行，启动器会等你退出，最多等 5 分钟。可以给这个 EXE 建个桌面快捷方式。

如果提示找不到 `chatgpt-desktop.exe`，在 Windows 设置里搜「应用执行别名」，检查 ChatGPT 对应的开关。部分安装渠道可能没有这个别名。

## 怎么知道修好了？

电脑别休眠，ChatGPT 也别关。选好这台电脑，给 Dot 发一条新消息，别接着等之前卡住的那条。

**Mac**

> 请只读查询这台 Mac 上最近最多 3 条本地 Codex 会话。只回数量或错误类型，不返回标题、链接或正文。不要打开会话、发送消息、执行命令或操作桌面。

**Windows**（也可以直接点启动器里的「复制只读验证指令」）

> 请只读查询这台 Windows 电脑上最近最多 3 条本地 Codex 会话。只回数量或错误类型，不返回标题、链接或正文。不要打开会话、发送消息、执行命令或操作桌面。

不用凑够 3 条，能正常返回数量就说明查询有了响应。至于能不能读写某条会话，这一步还测不出来。

## 系统代理都开了，为什么 Dot 还是控制不了 Codex？

即使 Codex 里已经开了 `respect_system_proxy = true`，ChatGPT 桌面端连到云端的 WebSocket 也可能还在直连。所以有时候，电脑上用 Codex 一切正常，换成 Dot 就卡住了。

如果你也在翻日志，可以搜一下 `codex-cloud-backend.chatgpt.com`、`durable` 和 `open_timeout`。[这份关于系统代理的故障报告](https://github.com/openai/codex/issues/49829) 里有类似的现象。也有人在 Windows 上遇到 [`list_threads` 和 `read_thread` 报 MCP -32000](https://github.com/openai/codex/issues/55897)。单凭这个错误码，还判断不了是不是代理的问题。

启动器向系统查询访问这个域名该走哪个代理，再给新启动的 ChatGPT 设置 `NODE_USE_ENV_PROXY=1`、`HTTPS_PROXY` 和 `NO_PROXY`。已经运行的进程拿不到这次的设置，所以要先退出。

## 重启后 `list_threads` 还是超时怎么办？

- 代理要支持 HTTP CONNECT，地址限 `127.0.0.1`、`localhost` 或 `::1`。纯 SOCKS、远端代理、地址里带账号密码的代理都不适用。检查一下绕过列表里有没有上面的域名。
- 只支持部分绕过规则。动态 PAC、复杂通配符和 `<local>` 可能跟系统里的表现不同。有内网直连需求的话，先核对这些规则。
- 换过代理端口，或者 ChatGPT 更新后自己重开了，就完全退出，再用启动器开一次。端口变了不用重新编译。
- Windows 版会检查本机代理端口，再等最多 90 秒看连接日志。如果一直显示「待确认」，可以直接问 Dot。客户端更新后，启动器有时认不出新的日志格式。

## 怎么恢复原样？

完全退出 ChatGPT，再从官方图标打开。要卸载就删掉启动器、快捷方式和解压目录。要重新编译的话，先移走旧的启动器。

启动器不改官方应用、系统代理、全局环境变量或 Codex 配置。ChatGPT 的子进程可能继承代理设置，其他 HTTPS 请求也可能受影响。只用你信任的本机代理。

Windows 的复制按钮只会往剪贴板写入上面的固定文字，不读取剪贴板，也不会自动发消息。反馈问题时说一下系统、客户端版本和卡在哪一步就够了。请别贴整份日志、代理配置、会话链接或带个人信息的截图。

## English quick start

**ChatGPT Dot can't connect to Codex even though your computer is online?** If Dot can't read local Codex threads and `list_threads` times out, the desktop app's WebSocket may be bypassing your local proxy.

With your local HTTP CONNECT proxy enabled in system settings, download and extract the source ZIP. Run `macOS/build.command` on Mac or `Windows/build.cmd` on Windows. Fully quit ChatGPT, then open **Dot Codex.app** or **DotProxy.exe**. Ask Dot how many of the last three local Codex threads it can list. To undo the change, quit ChatGPT and reopen it from the original icon.

dot-codex-connection-fix 是非官方工具，采用 [MIT 许可证](LICENSE)。
