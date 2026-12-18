// macOS JavaScript for Automation (JXA). Run with Script Editor or osascript.
ObjC.import('AppKit')
ObjC.import('CFNetwork')

const appPath = '/Applications/ChatGPT.app'
const bundleID = 'com.openai.codex'
const backend = 'codex-cloud-backend.chatgpt.com'

function notice(message) {
    const alert = $.NSAlert.alloc.init
    alert.messageText = 'Dot + Codex'
    alert.informativeText = message
    alert.runModal
}

function noProxy(exceptions) {
    const entries = ['localhost', '127.0.0.1', '::1', '[::1]']
    for (const raw of exceptions || []) {
        if (typeof raw !== 'string') continue
        const item = raw.trim().toLowerCase()
        if (item === '*') return null
        // Node accepts exact hosts, suffixes and optional ports. Never pass a URL or user info.
        if (/^(?:(?:\*?\.)?[a-z0-9_-]+(?:\.[a-z0-9_-]+)*|\[[0-9a-f:]+\])(?::[0-9]{1,5})?$/.test(item)) {
            const host = item.replace(/:443$/, '').replace(/^\*\./, '.')
            if (host === backend || (host.startsWith('.') &&
                (backend === host.slice(1) || backend.endsWith(host)))) return null
            entries.push(item)
            continue
        }
        // Keep both forms for clients using CIDR or Node's inclusive IPv4 ranges.
        const m = item.match(/^(\d{1,3}(?:\.\d{1,3}){3})\/(\d{1,2})$/)
        if (!m || +m[2] > 32) continue
        const bytes = m[1].split('.').map(Number)
        if (bytes.some(n => n > 255)) continue
        const ip = bytes.reduce((a, b) => a * 256 + b, 0)
        const span = Math.pow(2, 32 - Number(m[2]))
        const start = Math.floor(ip / span) * span
        const dotted = n => [24, 16, 8, 0].map(i => (n >>> i) & 255).join('.')
        entries.push(item, dotted(start) + '-' + dotted(start + span - 1))
    }
    return [...new Set(entries)].join(',')
}

function proxyEnvironment(settings) {
    // Use this URL to look up the system route locally. No HTTP request is made.
    const url = $.NSURL.URLWithString('https://' + backend + '/')
    const ref = $.CFNetworkCopyProxiesForURL(url, settings)
    const route = ObjC.deepUnwrap(ObjC.castRefToObject(ref))[0]
    if (!route || !['kCFProxyTypeHTTP', 'kCFProxyTypeHTTPS'].includes(route.kCFProxyTypeKey)) return null
    const host = String(route.kCFProxyHostNameKey).toLowerCase()
    const port = route.kCFProxyPortNumberKey
    if (!['127.0.0.1', 'localhost', '::1', '[::1]'].includes(host)) return null
    if (!Number.isInteger(port) || port < 1 || port > 65535) return null
    const local = host === '::1' ? '[::1]' : host
    const bypass = noProxy(ObjC.deepUnwrap(settings.objectForKey('ExceptionsList')))
    if (!bypass) return null
    return {
        NODE_USE_ENV_PROXY: '1',
        HTTPS_PROXY: 'http://' + local + ':' + port,
        NO_PROXY: bypass
    }
}

function launch(path, env) {
    const config = $.NSWorkspaceOpenConfiguration.configuration
    config.environment = $(env)
    config.createsNewApplicationInstance = false
    config.addsToRecentItems = false
    $.NSWorkspace.sharedWorkspace.openApplicationAtURLConfigurationCompletionHandler(
        $.NSURL.fileURLWithPath(path), config, null)
}

function run() {
    const app = $.NSBundle.bundleWithPath(appPath)
    if (app.isNil() || ObjC.unwrap(app.bundleIdentifier) !== bundleID)
        return notice('请确认 ChatGPT 安装在“应用程序”文件夹，且支持本地 Codex。')
    if ($.NSRunningApplication.runningApplicationsWithBundleIdentifier(bundleID).count > 0)
        return notice('ChatGPT 已在运行。请保存工作，切到 ChatGPT 按 ⌘Q 完全退出，再打开这个启动器。')
    const settings = ObjC.castRefToObject($.CFNetworkCopySystemProxySettings())
    const env = settings.isNil() ? null : proxyEnvironment(settings)
    if (!env)
        return notice('当前没有适用的本机 HTTPS 系统代理。请检查代理开关或绕过规则。仅支持本机 HTTP CONNECT 代理。')
    launch(appPath, env)
}
