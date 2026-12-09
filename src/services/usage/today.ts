import { create } from 'zustand'
import { scanSessions } from '../chat/db.js'
import { useChatStore } from '../chat/store.js'
import type { Session } from '../chat/types.js'
import type { MessageUsage } from '../api/types.js'
import { costOfUsage, totalTokens } from './pricing.js'

export type UsageTotals = {
  /** 估算花费（元） */
  cost: number
  /** 缓存未命中的输入 token */
  inputTokens: number
  /** 缓存命中的输入 token */
  cachedTokens: number
  outputTokens: number
  /** 计入统计的回复条数 */
  replies: number
}

export const emptyTotals = (): UsageTotals => ({
  cost: 0,
  inputTokens: 0,
  cachedTokens: 0,
  outputTokens: 0,
  replies: 0,
})

const accumulate = (totals: UsageTotals, usage: MessageUsage, model: string | null, at: number) => {
  totals.cost += costOfUsage(usage, model, at)
  totals.inputTokens += Math.max(0, usage.input_tokens || 0) + Math.max(0, usage.cache_creation_input_tokens || 0)
  totals.cachedTokens += Math.max(0, usage.cache_read_input_tokens || 0)
  totals.outputTokens += Math.max(0, usage.output_tokens || 0)
  totals.replies += 1
}

/** 把单个会话里 createdAt 不早于 from 的回复用量累加进 totals */
export const collectSessionUsage = (session: Session, from: number, totals: UsageTotals) => {
  for (const message of session.messages) {
    if (message.role !== 'assistant' || !message.usage) {
      continue
    }
    if (message.createdAt < from) {
      continue
    }
    accumulate(totals, message.usage, message.model, message.createdAt)
  }
  return totals
}

/** 单条回复的 token 数与费用，用于消息下方的「本轮花费」 */
export const describeReplyUsage = (usage: MessageUsage, model: string | null, at: number) => ({
  cost: costOfUsage(usage, model, at),
  tokens: totalTokens(usage),
})

const startOfToday = (now = Date.now()) => {
  const date = new Date(now)
  date.setHours(0, 0, 0, 0)
  return date.getTime()
}

const REFRESH_INTERVAL_MS = 20_000

/** 已经即时计入的回复 id，避免同一条回复被重复累加 */
const recordedReplies = new Set<string>()

type TodayUsageState = {
  totals: UsageTotals
  loading: boolean
  updatedAt: number
  refresh: (force?: boolean) => Promise<void>
}

let inFlight: Promise<void> | null = null
let lastRun = 0

/** 回复刚结束时先就地累加一次，侧边栏立刻有数；随后由 refresh 用本地存储校正。 */
export const recordReplyUsage = (
  messageId: string,
  usage: MessageUsage,
  model: string | null,
  at: number
) => {
  if (recordedReplies.has(messageId)) {
    return
  }
  recordedReplies.add(messageId)
  const totals = { ...useTodayUsage.getState().totals }
  accumulate(totals, usage, model, at)
  useTodayUsage.setState({ totals })
}

/** 今日用量：优先读内存里的会话缓存，其余会话从本地存储流式补齐。 */
export const useTodayUsage = create<TodayUsageState>((set) => ({
  totals: emptyTotals(),
  loading: false,
  updatedAt: 0,
  refresh: async (force = false) => {
    if (inFlight) {
      return inFlight
    }
    if (!force && Date.now() - lastRun < REFRESH_INTERVAL_MS) {
      return
    }
    inFlight = (async () => {
      set({ loading: true })
      const from = startOfToday()
      const totals = emptyTotals()
      const scanned = new Set<string>()
      const { sessions, sessionCache } = useChatStore.getState()
      for (const summary of sessions) {
        const cached = Object.hasOwn(sessionCache, summary.id) ? sessionCache[summary.id] : undefined
        if (!cached) {
          continue
        }
        scanned.add(summary.id)
        collectSessionUsage(cached, from, totals)
      }
      try {
        if (scanned.size < sessions.length) {
          await scanSessions((session) => {
            collectSessionUsage(session, from, totals)
            return true
          }, scanned)
        }
        lastRun = Date.now()
        set({ totals, loading: false, updatedAt: lastRun })
      } catch {
        // 读取失败时保留已有数据，避免侧边栏闪成 0
        set({ loading: false })
      }
    })().finally(() => {
      inFlight = null
    })
    return inFlight
  },
}))
