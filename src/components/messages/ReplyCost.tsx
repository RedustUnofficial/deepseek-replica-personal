import { memo } from 'react'
import { useTranslate } from '../../i18n/index.js'
import { useSettings } from '../../services/settings.js'
import type { AssistantMessage as AssistantMessageType } from '../../services/chat/types.js'
import {
  costOfUsage,
  formatCny,
  formatTokens,
  isPeakTime,
} from '../../services/usage/pricing.js'
import styles from './ReplyCost.module.css'

/** 每条回复结束后显示本轮花费与 token 消耗（按官方价目表本地估算） */
export const ReplyCost = memo(function ReplyCost({
  message,
}: {
  message: AssistantMessageType
}) {
  const t = useTranslate()
  const show = useSettings((state) => state.showReplyCost)
  const usage = message.usage
  if (!show || !usage) {
    return null
  }
  const at = message.createdAt || Date.now()
  const cost = costOfUsage(usage, message.model, at)
  const period = isPeakTime(at) ? t('usageCostPeak') : t('usageCostOffPeak')
  const input =
    Math.max(0, usage.input_tokens || 0) + Math.max(0, usage.cache_creation_input_tokens || 0)
  const output = Math.max(0, usage.output_tokens || 0)
  return (
    <div
      className={styles.cost}
      title={t('usageReplyCostTooltip', {
        model: message.model ?? 'deepseek-flash',
        period,
      })}
    >
      <span className={styles.amount}>{t('usageReplyCost', { cost: formatCny(cost) })}</span>
      <span className={styles.separator} aria-hidden="true">
        ·
      </span>
      <span className={styles.tokens}>
        {t('usageReplyTokens', {
          input: formatTokens(input + Math.max(0, usage.cache_read_input_tokens || 0)),
          output: formatTokens(output),
        })}
      </span>
    </div>
  )
})
