import { useEffect, useState, type ReactNode } from 'react'
import { useTranslate } from '../../i18n/index.js'
import { useSettings } from '../../services/settings.js'
import { useBalance } from '../../services/usage/balance.js'
import {
  formatCny,
  formatDuration,
  nextPeakChangeAt,
  isPeakTime,
} from '../../services/usage/pricing.js'
import { useTodayUsage } from '../../services/usage/today.js'
import { Button } from '../base/Button.js'
import { Modal } from '../base/Modal.js'
import styles from './UsagePanel.module.css'

const TICK_MS = 30_000

/** 用量与余额详情面板：今日明细、账户余额、峰谷时段 */
export const UsagePanel = ({ onClose }: { onClose: () => void }) => {
  const t = useTranslate()
  const apiKey = useSettings((state) => state.apiKey)
  const customEndpoint = useSettings((state) => Boolean(state.chatConfig.endpoint))
  const totals = useTodayUsage((state) => state.totals)
  const refreshToday = useTodayUsage((state) => state.refresh)
  const info = useBalance((state) => state.info)
  const status = useBalance((state) => state.status)
  const error = useBalance((state) => state.error)
  const refreshBalance = useBalance((state) => state.refresh)
  const [now, setNow] = useState(Date.now)

  useEffect(() => {
    void refreshToday(true)
  }, [refreshToday])

  useEffect(() => {
    if (apiKey && !customEndpoint) {
      void refreshBalance(apiKey, true)
    }
  }, [apiKey, customEndpoint, refreshBalance])

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), TICK_MS)
    return () => clearInterval(timer)
  }, [])

  const peak = isPeakTime(now)
  const next = nextPeakChangeAt(now)
  const symbol = info?.currency === 'USD' ? '$' : '¥'
  const peakLabel = peak ? t('usageCostPeak') : t('usageCostOffPeak')

  let balanceBody: ReactNode
  if (customEndpoint) {
    balanceBody = <p className={styles.hint}>{t('usagePanelCustomEndpoint')}</p>
  } else if (!apiKey) {
    balanceBody = <p className={styles.hint}>{t('usagePanelNoKey')}</p>
  } else if (info) {
    balanceBody = (
      <>
        <div className={styles.total}>
          <span className={styles.totalValue}>
            {symbol}
            {info.total.toFixed(2)}
          </span>
          <span className={styles.totalLabel}>{t('usagePanelTotal')}</span>
        </div>
        <dl className={styles.rows}>
          <div className={styles.row}>
            <dt>{t('usagePanelGranted')}</dt>
            <dd>
              {symbol}
              {info.granted.toFixed(2)}
            </dd>
          </div>
          <div className={styles.row}>
            <dt>{t('usagePanelToppedUp')}</dt>
            <dd>
              {symbol}
              {info.toppedUp.toFixed(2)}
            </dd>
          </div>
        </dl>
      </>
    )
  } else if (status === 'loading') {
    balanceBody = <p className={styles.hint}>{t('usagePanelLoading')}</p>
  } else {
    balanceBody = <p className={styles.hint}>{t('usagePanelError')}</p>
  }

  return (
    <Modal
      title={t('usagePanelTitle')}
      closable
      onClose={onClose}
      className={styles.modal}
      footer={
        <div className={styles.footer}>
          {error && status === 'error' ? <span className={styles.error}>{error}</span> : null}
          <Button
            size="s"
            variant="outlined"
            disabled={!apiKey || customEndpoint || status === 'loading'}
            onClick={() => {
              if (apiKey) {
                void refreshBalance(apiKey, true)
              }
              void refreshToday(true)
            }}
          >
            {t('usagePanelRefresh')}
          </Button>
        </div>
      }
    >
      <section className={styles.section}>
        <h3 className={styles.sectionTitle}>{t('usagePanelTodayTitle')}</h3>
        <div className={styles.costLine}>
          <span className={styles.costValue}>{formatCny(totals.cost)}</span>
          <span className={styles.costLabel}>
            {t('usagePanelCost')} · {totals.replies} {t('usagePanelReplies')}
          </span>
        </div>
        <dl className={styles.rows}>
          <div className={styles.row}>
            <dt>{t('usagePanelInput')}</dt>
            <dd>{totals.inputTokens.toLocaleString()}</dd>
          </div>
          <div className={styles.row}>
            <dt>{t('usagePanelCached')}</dt>
            <dd>{totals.cachedTokens.toLocaleString()}</dd>
          </div>
          <div className={styles.row}>
            <dt>{t('usagePanelOutput')}</dt>
            <dd>{totals.outputTokens.toLocaleString()}</dd>
          </div>
        </dl>
      </section>

      <section className={styles.section}>
        <h3 className={styles.sectionTitle}>{t('usagePanelBalanceTitle')}</h3>
        {balanceBody}
      </section>

      <section className={styles.section}>
        <h3 className={styles.sectionTitle}>{t('usagePanelPeriod')}</h3>
        <div className={styles.periodLine}>
          <span className={peak ? styles.peak : styles.offPeak}>{peakLabel}</span>
          {next ? (
            <span className={styles.nextChange}>
              {t('usagePanelNextChange')} · {formatDuration(next - now)}
            </span>
          ) : null}
        </div>
        <p className={styles.note}>{t('usageCardPeakHint')}</p>
        <p className={styles.note}>{t('usagePanelNote')}</p>
      </section>
    </Modal>
  )
}
