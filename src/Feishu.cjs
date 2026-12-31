'use strict'; // 仅由飞书窗口按需启动，浏览器由本次调用负责关闭
const fs = require('node:fs'); // 通过管道读取请求
const path = require('node:path'); // 固定依赖和会话目录
const os = require('node:os'); // 识别本机已安装的飞书技能
const origin = 'https://oa.feishu.cn'; // 只在飞书汇报站点操作
const entry = origin + '/report/record/entry'; // 从汇报首页进入当前周期
const titles = ['今日总结', '明日计划', '需要协调与帮助']; // 对应 DailyNote 草稿顺序
const day = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Asia/Shanghai' }); // 飞书日报使用北京时间
let clicked = false; // 一旦准备点击，后续异常按结果不明处理

// 预期错误仅向窗口返回可读说明，不传递脚本日志、网页正文或请求头。
class Notice extends Error {}

// 网页请求结束时只匹配指定站点和动作，不检查浏览器凭据。
function matches(response, action) {
    return response.url().split('?')[0] === origin + '/report/v3/api/' + action && // 排除重定向及其他接口
        response.request().method() === 'POST'; // 忽略预检
}

// 点击模板或侧栏前先监听网页自己的请求，只接受服务端成功回执。
async function readAfterClick(page, control, action, ruleId) {
    const [response] = await Promise.all([ // 先监听再点击，防止错过快速响应
        page.waitForResponse(r => matches(r, action) && // 首页也会请求列表，只接收当前模板的响应
            (!ruleId || String(r.request().postDataJSON().ruleId) === String(ruleId))), // 对照填写页的模板编号
        control.click() // 找不到或匹配多个控件时停止
    ]);
    const result = await response.json(); // 只使用页面已获授权的数据
    if (!response.ok() || result.code !== 0 || !result.data) throw new Notice('飞书查询失败，请检查登录和模板权限。'); // 禁止带病发送
    return result.data; // 只交给本次操作解析
}

// 读取飞书的当期填写信息，排除同名、禁填、未知栏目及不明确的收件人。
function describe(view, name) {
    if (!view.ruleId || view.ruleName !== name || !view.fromUser?.userName || !view.fromUser.userId) // 账号与模板都需要明确
        throw new Notice('无法确认飞书账号或模板，请检查模板全名。'); // 不猜测当前身份
    if (view.ruleDeleted || view.forbidWrite || view.isTimeout || view.isExceededTimes) // 服从飞书本期限制
        throw new Notice('飞书当前不允许填写，请检查截止时间和已提交记录。'); // 不走补交入口
    const fields = view.form.fieldDefinitions.map(f => f.title.trim()); // 模板可能调整了显示顺序
    if (![2, 3].includes(fields.length) || !titles.slice(0, fields.length).every(t => fields.includes(t))) // 不按位置盲填
        throw new Notice('仅支持「今日总结」「明日计划」和可选的「需要协调与帮助」栏目。'); // 未识别的栏目不能静默遗漏
    const to = view.toGroupRules || []; // 保留飞书设置的接收范围
    const cc = view.ccGroupRules || []; // 不自行添加抄送
    if (!to.length || [...to, ...cc].some(g => !g.name)) throw new Notice('无法核对所有接收人，请在飞书中确认。'); // 不发送给未知对象
    const date = day.format(new Date()); // 以本次核对的北京时间为准
    const target = date + '（北京时间） · ' + name + ' · ' + view.fromUser.userName + // 预览提交身份
        '\n汇报给 ' + to.map(g => g.name).join('、') + '　抄送 ' + (cc.map(g => g.name).join('、') || '无'); // 展示列出的全部对象
    const key = JSON.stringify([target, view.ruleId, view.fromUser.userId, to, cc, fields]); // 同名账号或模板变化也要重新确认
    return { target, key, date, columns: fields.length }; // 预览不携带历史内容
}

// 解析飞书秒或毫秒时间戳，按北京时间比对当日记录。
function dateOf(value) {
    const n = Number(value); // 接口也可能返回数字字符串
    return n > 0 ? day.format(n > 1e12 ? n : n * 1000) : ''; // 空时间不视作已交
}

// 仅检查当前模板、当前填报人的当期记录，命中后阻止重复提交。
function alreadySent(records, user, date) {
    for (const period of records) { // 按飞书汇报周期查看
        const start = dateOf(period.periodStartTime); // 周期起始日期
        const end = dateOf(period.periodEndTime); // 周期截止日期
        for (const item of period.detailList || []) { // 同周期可能包含多人
            const commit = dateOf(item.commitTime); // 排除尚未提交的记录
            if (!commit || !(start && end ? start <= date && date <= end : commit === date)) continue; // 无周期时间时按提交日判断
            const from = item.reportFrom; // 以身份标识为准
            if (from.id ? String(from.id) === String(user.userId) : // 优先使用稳定的账号标识
                from.openId && user.userOpenId ? from.openId === user.userOpenId : from.name === user.userName) return true; // 兼容仅有姓名的记录
        }
    }
    return false; // 未发现本人已交记录
}

// 通过同一独立会话的新页面检查侧栏记录，不影响待填写的表单。
async function checkRecords(context, view, date) {
    const page = await context.newPage(); // 与填写页共享本次授权
    await page.goto(entry, { waitUntil: 'domcontentloaded' }); // 加载最新汇报列表
    const menu = page.getByText(view.ruleName, { exact: true }).and( // 菜单文字可能直接放在列表项内
        page.locator('menu li, menu li *, [role="menuitem"], [role="menuitem"] *')); // 不点击正文和同名统计项
    const list = await readAfterClick(page, menu, 'ListReportRecord', view.ruleId); // 由飞书页面请求本人可见记录
    if (!Array.isArray(list.ruleRecordList)) // 缺少列表时不能认定为未提交
        throw new Notice('未能核实本模板的提交记录，已停止。'); // 未确认状态时不填写
    if (alreadySent(list.ruleRecordList, view.fromUser, date)) throw new Notice('今天已提交过这份飞书日报，请勿重复提交。'); // 保留已有记录
    await page.close(); // 只保留填写页
}

// 在填写页面按标题查找唯一编辑区，避免多个栏目误用同一输入框。
function markEditors(names) {
    const editors = [...document.querySelectorAll('[contenteditable="true"]')].filter(e => e.getClientRects().length); // 只处理可见的富文本框
    if (editors.length !== names.length) return false; // 出现额外编辑区时不猜用途
    const labels = document.querySelectorAll('div,span,p,label'); // 与技能采用相同的标签范围
    for (const [i, title] of names.entries()) { // 不依赖页面排序
        const found = new Set(); // 父子标签可能同时显示一个标题
        for (const label of labels) { // 排除草稿正文里出现的同名文字
            if (label.closest('[contenteditable]') || label.children.length > 3) continue; // 只认表单标签
            if (label.innerText?.replace(/[\s*＊]+$/, '').trim() !== title && label.title !== title && label.getAttribute('aria-label') !== title) continue; // 兼容必填星号
            let parent = label.parentElement; // 向上找到独立栏位容器
            for (let depth = 0; parent && depth < 7; depth++, parent = parent.parentElement) { // 不跨越整个表单搜索
                const matches = editors.filter(e => parent.contains(e)); // 标题与编辑区必须同栏
                if (matches.length === 1) found.add(matches[0]); // 忽略多个输入框的公共容器
                if (matches.length) break; // 已找到最近的容器
            }
        }
        if (found.size !== 1) return false; // 缺失或歧义时不操作
        const [editor] = found; // 唯一对应的富文本框
        if (editor.hasAttribute('data-dailynote')) return false; // 防止两栏定位到同一处
        editor.setAttribute('data-dailynote', String(i)); // 仅在当前页有效
    }
    return true; // 全部栏位已一一对应
}

// 比较时忽略网页编辑器插入的零宽占位及 Windows 换行差别。
function normalize(value) {
    return value.replace(/[\u200B\uFEFF]/g, '').replace(/\r\n?/g, '\n').trim(); // 保留正文中的空行和空格
}

// 确认后先核对所有草稿，再填写空白栏，逐栏回读一致后只点一次提交。
async function send(page, values, preview, expires) {
    const submit = page.getByRole('button', { name: '提交', exact: true }); // 必须唯一
    await submit.waitFor({ state: 'visible' }); // 等待表单加载
    await page.locator('[contenteditable="true"]:visible').nth(values.length - 1).waitFor(); // 等待所有编辑区出现
    if (new URL(page.url()).origin !== origin || !await page.evaluate(markEditors, titles.slice(0, values.length))) // 不在登录页或未知表单填写
        throw new Notice('飞书表单与预览不一致，未填写。'); // 不写入任何一栏
    const editors = values.map((_, i) => page.locator('[data-dailynote="' + i + '"]')); // 按核对过的标题寻址
    const expected = values.map(normalize); // 用同一规则比较多行文本
    for (const [i, editor] of editors.entries()) { // 全部先核对，避免部分覆盖
        const current = normalize(await editor.innerText()); // 读取飞书上已有的草稿
        if (current && current !== expected[i]) throw new Notice('飞书已有不同草稿，未覆盖，请先在飞书核对。'); // 保留其他版本
    }
    for (const [i, editor] of editors.entries()) { // 只填写预览中非空的空白栏
        if (!expected[i] || normalize(await editor.innerText())) continue; // 不删除已有正文
        await editor.click(); // 聚焦对应富文本框
        const lines = values[i].split(/\r?\n/); // 按行保留段落
        for (const [index, line] of lines.entries()) { // 不使用系统剪贴板
            if (index) await editor.press('Enter'); // 保留换行
            if (line) await page.keyboard.insertText(line); // 按纯文本输入
        }
        await editor.blur(); // 触发表单校验
    }
    await page.waitForTimeout(1800); // 沿用技能中飞书富文本自动保存的等待时间
    for (const [i, editor] of editors.entries()) { // 最后一次逐栏回读
        if (normalize(await editor.innerText()) !== expected[i]) throw new Notice('飞书正文回读不一致，未提交，请核对网页草稿。'); // 不能跳过不一致的栏位
    }
    if (!await submit.isEnabled() || day.format(new Date()) !== preview.date || Date.now() >= expires) // 跨日或过期时即使已填入也不点击
        throw new Notice('预览已过期或飞书不允许提交，请核对网页草稿。'); // 已填文字可能被飞书暂存
    clicked = true; // 此后通信中断都不能重试
    const [response] = await Promise.all([ // 在唯一一次点击前等待提交接口
        page.waitForResponse(r => matches(r, 'PutReportDetail')), // 仅接受飞书提交回执
        submit.click({ timeout: 3000 }) // 不循环点击
    ]);
    const result = await response.json(); // 不依据按钮消失来推断成功
    if (!response.ok() || result.code !== 0) throw new Notice('飞书未确认成功，请先核实提交记录和网页草稿。'); // 保留不确定状态
    return { finished: true, message: '飞书已确认提交成功。' + (result.data?.reportId ? ' 回执号 ' + result.data.reportId : '') }; // 只回传编号
}

// 每次核对或提交都重新打开飞书当期表单，登录操作只等待写汇报入口。
async function run(context, request) {
    const page = context.pages()[0] || await context.newPage(); // 只使用独立会话的页面
    await page.goto(entry, { waitUntil: 'domcontentloaded' }); // 未授权时飞书自行跳转扫码页
    const write = page.getByRole('button', { name: '写汇报', exact: true }); // 沿用技能的登录成功标志
    const login = request.action === 'Login'; // 仅扫码时显示浏览器
    try {
        await write.waitFor({ timeout: login ? 120000 : 12000 }); // 扫码最多等两分钟
    } catch {
        throw new Notice(login ? '登录已取消或超时，请重新扫码。' : '未检测到飞书登录，请检查网络或扫码登录。'); // 未进入表单
    }
    if (new URL(page.url()).origin !== origin) throw new Notice('未进入飞书汇报首页。'); // 不在其他站点操作
    if (login) return { message: '飞书已登录，可读取模板并预览。' }; // 登录不触发填写
    await write.click(); // 打开模板选择面板
    const option = page.getByText(request.name, { exact: true }).and( // 模板名必须完全相同
        page.locator(':visible:not(menu *, aside *, [role="menuitem"], [role="menuitem"] *)')); // 排除侧栏与隐藏项
    const result = await readAfterClick(page, option, 'GetUserRuleWriteView'); // 等飞书自身加载表单
    const view = result.userRuleWriteViewWriteVO || result; // 兼容两种返回结构
    const preview = describe(view, request.name); // 确定当前人和收件人
    await checkRecords(context, view, preview.date); // 预览与提交两次均检查当期记录
    if (request.action === 'Check') { // 此时没有收到任何正文
        const ticket = JSON.stringify({ key: preview.key, expires: Date.now() + 900000 }); // 预览有效期十五分钟
        return { ticket, target: preview.target, columns: preview.columns, message: '请核对日期、账号、接收人和正文。预览 15 分钟内有效。' }; // 等待用户主动点击
    }
    if (request.action !== 'Submit' || !request.ticket) throw new Notice('请先读取模板并核对预览。'); // 禁止缺少确认的写入
    const ticket = JSON.parse(request.ticket); // 只使用本次窗口保留的凭据
    if (ticket.key !== preview.key || Date.now() >= ticket.expires || request.values.length !== preview.columns) // 发送对象或表单结构发生变化
        throw new Notice('预览已过期或飞书账号、模板、接收人已变化，请重新预览。'); // 不使用旧确认
    return send(page, request.values, preview, ticket.expires); // 仅此路径可以写入日报
}

// 从固定目录使用 Playwright，退出时只关闭本次打开的独立 Edge 会话。
async function main() {
    const request = JSON.parse(fs.readFileSync(0, 'utf8')); // 正文不进入命令行和临时文件
    const root = [__dirname, path.join(os.homedir(), '.feishu-daily-mcp')] // 已安装技能的用户可以共用依赖
        .map(dir => path.join(dir, 'node_modules', 'playwright-core')).find(p => fs.existsSync(path.join(p, 'package.json'))); // 不搜索当前工程
    if (!root) throw new Notice('缺少 playwright-core，请按 README 的「飞书汇报」步骤安装。'); // 不在后台下载软件
    const { chromium } = require(root); // 使用本机 Edge，不下载 Chromium
    const context = await chromium.launchPersistentContext(path.join(__dirname, 'daily-edge-profile'), { // 会话不与日常浏览器共享
        channel: 'msedge', headless: request.action !== 'Login', // 仅扫码可见
        viewport: { width: 1440, height: 900 }, timezoneId: 'Asia/Shanghai' // 与日期判断一致
    });
    try {
        context.setDefaultTimeout(15000); // 站点改版或网络异常时限时退出
        return await run(context, request); // 每次只处理一个动作
    } finally {
        await context.close(); // 释放本次会话目录锁，不干预其他浏览器
    }
}

// 将一份处理结果交还给窗口，不输出网页日志。
function reply(result) {
    process.stdout.write(JSON.stringify(result)); // 回传 UTF-8 结构化数据
}

// 异常时只报告可确认的状态，点击后绝不自动重发。
function failed(error) {
    const message = clicked ? '提交结果不明，请先在飞书核实，勿重复提交。' : // 回执缺失或失败均需人工确认
        error instanceof Notice ? error.message : '未能完成操作，请检查 Edge、会话占用、模板全名及网页草稿。'; // 隐藏含本地路径的异常
    reply({ message, finished: clicked }); // 禁止在当前窗口重复发送
}

main().then(reply, failed); // 每次调用完成后进程自然退出
