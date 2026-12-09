import { create } from 'zustand'
import { API_ORIGIN } from '../api/client.js'

/** GET /user/balance 的返回结构（官方文档：api-docs.deepseek.com/zh-cn/api/get-user-balance） */
type BalanceResponse = {
  is_available?: boolean
  balance_infos?: Array<{
    currency?: string
    total_balance?: string
    granted_balance?: string
    topped_up_balance?: string
  }>
}

export type BalanceInfo = {
  currency: string
  total: number
  granted: number
  toppedUp: number
  available: boolean
}

export type BalanceStatus = 'idle' | 'loading' | 'ready' | 'error'

const BALANCE_URL = `${API_ORIGIN}/user/balance`
/** 余额刷新间隔：官方没有推送，轮询太勤会被限流 */
const REFRESH_INTERVAL_MS = 30_000
const TIMEOUT_MS = 15_000

const toNumber = (value: string | undefined): number => {
  const parsed = Number.parseFloat(value ?? '')
  return Number.isFinite(parsed) ? parsed : 0
}

/** 优先取人民币余额；只有美元账户时退回第一条 */
const pickBalance = (body: BalanceResponse): BalanceInfo | null => {
  const infos = body.balance_infos ?? []
  if (infos.length === 0) {
    return null
  }
  const info = infos.find((item) => item.currency === 'CNY') ?? infos[0]
  return {
    currency: info.currency === 'USD' ? 'USD' : 'CNY',
    total: toNumber(info.total_balance),
    granted: toNumber(info.granted_balance),
    toppedUp: toNumber(info.topped_up_balance),
    available: Boolean(body.is_available),
  }
}

type BalanceState = {
  info: BalanceInfo | null
  status: BalanceStatus
  error: string | null
  fetchedAt: number
  refresh: (apiKey: string, force?: boolean) => Promise<void>
}

let inFlight: Promise<void> | null = null
let lastKey = ''
let lastRun = 0

/** 账号余额：只在 `api.deepseek.com` 下可用，自定义接口时不展示 */
export const useBalance = create<BalanceState>((set) => ({
  info: null,
  status: 'idle',
  error: null,
  fetchedAt: 0,
  refresh: async (apiKey, force = false) => {
    if (!apiKey) {
      set({ info: null, status: 'idle', error: null })
      return
    }
    if (inFlight) {
      return inFlight
    }
    if (!force && lastKey === apiKey && Date.now() - lastRun < REFRESH_INTERVAL_MS) {
      return
    }
    inFlight = (async () => {
      set({ status: 'loading', error: null })
      const controller = new AbortController()
      const timer = setTimeout(() => controller.abort(), TIMEOUT_MS)
      try {
        const response = await fetch(BALANCE_URL, {
          method: 'GET',
          headers: { Authorization: `Bearer ${apiKey}` },
          signal: controller.signal,
        })
        if (!response.ok) {
          throw new Error(`HTTP ${response.status}`)
        }
        const body = (await response.json()) as BalanceResponse
        const info = pickBalance(body)
        if (!info) {
          throw new Error('empty balance')
        }
        lastKey = apiKey
        lastRun = Date.now()
        set({ info, status: 'ready', error: null, fetchedAt: lastRun })
      } catch (error) {
        set({
          status: 'error',
          error: error instanceof Error ? error.message : String(error),
          fetchedAt: Date.now(),
        })
      } finally {
        clearTimeout(timer)
      }
    })().finally(() => {
      inFlight = null
    })
    return inFlight
  },
}))

/** 今日用量里「已花掉」的部分会从余额里扣减，侧边栏用它做「剩余额度」的兜底展示 */
export const balanceCurrencySymbol = (currency: string) => (currency === 'USD' ? '$' : '¥')

export const resetBalance = () => {
  lastKey = ''
  lastRun = 0
  useBalance.setState({ info: null, status: 'idle', error: null, fetchedAt: 0 })
}

export const getBalanceState = () => useBalance.getState()
