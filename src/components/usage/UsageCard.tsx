import clsx from 'clsx'
import { memo, useEffect, useState } from 'react'
import { useTranslate } from '../../i18n/index.js'
import { useSettings } from '../../services/settings.js'
import { useChatStore } from '../../services/chat/store.js'
import { useBalance } from '../../services/usage/balance.js'
import {
  formatCny,
  formatDuration,
  formatTokens,
  isPeakTime,
  nextPeakChangeAt,
} from '../../services/usage/pricing.js'
import { useTodayUsage } from '../../services/usage/today.js'
import { UsagePanel } from './UsagePanel.js'
import styles from './UsageCard.module.css'

const TICK_MS = 30_000

/** 侧边栏底部的用量小卡：今日已用、账户余额、峰谷时段，点击展开详情 */
export const UsageCard = memo(function UsageCard() {
  const t = useTranslate()
  const show = useSettings((state) => state.showUsageCard)
  const apiKey = useSettings((state) => state.apiKey)
  const customEndpoint = useSettings((state) => Boolean(state.chatConfig.endpoint))
  const totals = useTodayUsage((state) => state.totals)
  const refreshToday = useTodayUsage((state) => state.refresh)
  const sessions = useChatStore((state) => state.sessions)
  const balance = useBalance((state) => state.info)
  const refreshBalance = useBalance((state) => state.refresh)
  const [now, setNow] = useState(Date.now)
  const [panelOpen, setPanelOpen] = useState(false)

  // 会话列表就绪/变化后再统计一次：刚挂载时 sessions 可能还是空的（刷新页面后今日用量会显示 0）
  useEffect(() => {
    void refreshToday(true)
  }, [refreshToday, sessions])

  useEffect(() => {
    if (apiKey && !customEndpoint) {
      void refreshBalance(apiKey)
    }
  }, [apiKey, customEndpoint, refreshBalance])

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), TICK_MS)
    return () => clearInterval(timer)
  }, [])

  if (!show) {
    return null
  }

  const peak = isPeakTime(now)
  const next = nextPeakChangeAt(now)
  const periodLabel = peak ? t('usageCostPeak') : t('usageCostOffPeak')
  const switchIn = next
    ? t('usageCardSwitchIn', {
        duration: formatDuration(next - now),
        period: peak ? t('usageCostOffPeak') : t('usageCostPeak'),
      })
    : ''

  const balanceText = customEndpoint
    ? '—'
    : balance
      ? `${balance.currency === 'USD' ? '$' : '¥'}${balance.total.toFixed(2)}`
      : '—'

  return (
    <>
      <button
        type="button"
        className={styles.card}
        aria-label={t('usageCardOpenHint')}
        onClick={() => setPanelOpen(true)}
      >
        <span className={styles.row}>
          <span className={styles.cell}>
            <span className={styles.label}>{t('usageCardToday')}</span>
            <span className={styles.value}>{formatCny(totals.cost)}</span>
          </span>
          <span className={styles.cell}>
            <span className={styles.label}>{t('usageCardBalance')}</span>
            <span className={styles.value}>{balanceText}</span>
          </span>
        </span>
        <span className={styles.row}>
          <span
            className={clsx(styles.period, peak ? styles.periodPeak : styles.periodOffPeak)}
            title={t('usageCardPeakHint')}
          >
            <span className={styles.dot} aria-hidden="true" />
            {periodLabel}
          </span>
          <span className={styles.meta}>
            {formatTokens(totals.inputTokens + totals.cachedTokens + totals.outputTokens)} tok
            {switchIn ? ` · ${switchIn}` : ''}
          </span>
        </span>
      </button>
      {panelOpen ? <UsagePanel onClose={() => setPanelOpen(false)} /> : null}
    </>
  )
})
