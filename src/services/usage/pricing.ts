import type { MessageUsage } from '../api/types.js'

/**
 * DeepSeek 官方价目表（元 / 百万 tokens），按「[空闲时段价, 高峰时段价]」排列。
 * 来源：https://api-docs.deepseek.com/zh-cn/quick_start/pricing
 *
 * 高峰时段：北京时间周一至周五（不含中国法定节假日）9:00–12:00、14:00–18:00；
 * 其余时段（含周末、调休上班的周末、法定节假日全天）按空闲价计费，空闲价 = 高峰价的一半。
 */
type PriceSet = {
  /** 输入，缓存命中 */
  hit: [number, number]
  /** 输入，缓存未命中（含缓存写入） */
  miss: [number, number]
  /** 输出 */
  out: [number, number]
}

const FLASH_PRICE: PriceSet = { hit: [0.02, 0.04], miss: [1, 2], out: [4, 8] }
const PRO_PRICE: PriceSet = { hit: [0.15, 0.3], miss: [4.5, 9], out: [13.5, 27] }

/** 键按子串匹配，先匹配到的优先；未列出的模型按 Flash 价估算。 */
const PRICING: ReadonlyArray<readonly [string, PriceSet]> = [
  ['deepseek-flash', FLASH_PRICE],
  // 旧模型名，请求实际由 V4.1-Flash 提供服务并按 Flash 计费
  ['deepseek-v4-flash', FLASH_PRICE],
  ['deepseek-v4-flash-vision-exp', FLASH_PRICE],
  ['deepseek-v4-pro', PRO_PRICE],
  // 更早的通用名：官方已下线，按 Flash 价近似
  ['deepseek-chat', FLASH_PRICE],
  ['deepseek-reasoner', FLASH_PRICE],
]

/** 高峰时段（北京时间，左闭右开） */
const PEAK_HOURS: ReadonlyArray<readonly [number, number]> = [
  [9, 12],
  [14, 18],
]

/** 2026 年法定节假日（仅列放假的工作日；调休上班日都是周末，按周末规则已算谷价） */
const HOLIDAY_VALLEY: ReadonlySet<string> = new Set([
  '2026-01-01',
  '2026-01-02',
  '2026-01-03',
  '2026-02-15',
  '2026-02-16',
  '2026-02-17',
  '2026-02-18',
  '2026-02-19',
  '2026-02-20',
  '2026-02-21',
  '2026-02-22',
  '2026-02-23',
  '2026-04-04',
  '2026-04-05',
  '2026-04-06',
  '2026-05-01',
  '2026-05-02',
  '2026-05-03',
  '2026-05-04',
  '2026-05-05',
  '2026-06-19',
  '2026-06-20',
  '2026-06-21',
  '2026-09-25',
  '2026-09-26',
  '2026-09-27',
  '2026-10-01',
  '2026-10-02',
  '2026-10-03',
  '2026-10-04',
  '2026-10-05',
  '2026-10-06',
  '2026-10-07',
])
// TODO: 每年 11 月国务院公布次年放假安排后，把新一年的日期补进 HOLIDAY_VALLEY。

const BEIJING_OFFSET_MS = 8 * 3600_000

/** 以「北京时间」读取的系统时间（用 UTC 读取器即可拿到北京日历日/小时） */
const toBeijing = (timeMs: number) => new Date(timeMs + BEIJING_OFFSET_MS)

const beijingDateKey = (timeMs: number) => toBeijing(timeMs).toISOString().slice(0, 10)

/** 是否处于高峰时段（按北京时间判断，含周末与法定节假日规则） */
export const isPeakTime = (timeMs: number): boolean => {
  const bj = toBeijing(timeMs)
  const day = bj.getUTCDay()
  if (day === 0 || day === 6) {
    return false
  }
  if (HOLIDAY_VALLEY.has(beijingDateKey(timeMs))) {
    return false
  }
  const hour = bj.getUTCHours()
  return PEAK_HOURS.some(([start, end]) => hour >= start && hour < end)
}

/**
 * 下一个峰谷切换时刻（毫秒）。只扫北京时间 0/9/12/14/18 点的小时边界，
 * 扫描 12 天以覆盖最长的春节假期。
 */
export const nextPeakChangeAt = (timeMs: number): number | null => {
  const current = isPeakTime(timeMs)
  const day0 = Math.floor((timeMs + BEIJING_OFFSET_MS) / 86_400_000) * 86_400_000
  for (let day = 0; day <= 12; day += 1) {
    for (const edge of [0, 9, 12, 14, 18]) {
      const candidate = day0 + day * 86_400_000 + edge * 3600_000 - BEIJING_OFFSET_MS
      if (candidate <= timeMs + 1000) {
        continue
      }
      if (isPeakTime(candidate) !== current) {
        return candidate
      }
    }
  }
  return null
}

const priceSetFor = (model: string | null | undefined): PriceSet => {
  const name = (model ?? '').toLowerCase()
  for (const [key, price] of PRICING) {
    if (name.includes(key)) {
      return price
    }
  }
  return FLASH_PRICE
}

const priceIndex = (timeMs: number) => (isPeakTime(timeMs) ? 1 : 0)

/**
 * 本轮费用（元）。缓存写入按「未命中」计价，与官方「按输入 token 计费」一致。
 * 官方未公开单独的缓存写入单价，这里按未命中价保守估算。
 */
export const costOfUsage = (
  usage: MessageUsage,
  model: string | null | undefined,
  timeMs: number
): number => {
  const price = priceSetFor(model)
  const index = priceIndex(timeMs)
  const hit = Math.max(0, usage.cache_read_input_tokens || 0)
  const miss = Math.max(0, usage.input_tokens || 0) + Math.max(0, usage.cache_creation_input_tokens || 0)
  const out = Math.max(0, usage.output_tokens || 0)
  return (hit * price.hit[index] + miss * price.miss[index] + out * price.out[index]) / 1_000_000
}

/** 本轮消耗的 token 总数（用于展示） */
export const totalTokens = (usage: MessageUsage): number =>
  Math.max(0, usage.input_tokens || 0) +
  Math.max(0, usage.cache_creation_input_tokens || 0) +
  Math.max(0, usage.cache_read_input_tokens || 0) +
  Math.max(0, usage.output_tokens || 0)

/** 元；小额保留 4 位，大额保留 2 位 */
export const formatCny = (value: number): string => {
  if (!Number.isFinite(value) || value <= 0) {
    return '¥0'
  }
  if (value < 0.01) {
    return `¥${value.toFixed(4)}`
  }
  if (value < 1) {
    return `¥${value.toFixed(3)}`
  }
  return `¥${value.toFixed(2)}`
}

/** token 数量：1234 → 1.2k，1_234_567 → 1.23M */
export const formatTokens = (value: number): string => {
  if (!Number.isFinite(value) || value <= 0) {
    return '0'
  }
  if (value < 1000) {
    return String(Math.round(value))
  }
  if (value < 1_000_000) {
    const thousands = value / 1000
    return `${thousands < 10 ? thousands.toFixed(1) : Math.round(thousands)}k`
  }
  return `${(value / 1_000_000).toFixed(2)}M`
}

/** 「2 小时 13 分」这类粗粒度时长，用于峰谷倒计时 */
export const formatDuration = (ms: number): string => {
  if (!Number.isFinite(ms) || ms <= 0) {
    return '0'
  }
  const minutes = Math.round(ms / 60_000)
  if (minutes < 60) {
    return `${minutes}m`
  }
  const hours = Math.floor(minutes / 60)
  const rest = minutes % 60
  return rest ? `${hours}h ${rest}m` : `${hours}h`
}
