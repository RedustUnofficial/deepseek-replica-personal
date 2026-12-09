import clsx from 'clsx'
import { useLayoutEffect, useRef, useState, type CSSProperties, type ReactNode } from 'react'
import { useTranslate } from '../../i18n/index.js'
import { IconChevronDownOutline14 } from '../base/icons.js'
import styles from './CollapsibleMessage.module.css'

/** 折叠后保留的行数；用户消息与 AI 回复共用同一套逻辑 */
export const COLLAPSE_LINES = 6

/**
 * 长内容折叠：按 6 行高度截断，测出内容更高时给出「展开全文 / 收起」。
 * 用户消息气泡与 AI 回复正文都用它，保证两边折叠行为一致。
 */
export const CollapsibleMessage = ({
  children,
  enabled,
  className,
  lineHeight = 24,
  contentKey,
  fade = true,
}: {
  children: ReactNode
  /** 关闭时不截断，也不显示按钮 */
  enabled: boolean
  /** 加在测量容器上（例如用户气泡的样式类） */
  className?: string
  /** 该区域的行高（px），决定 6 行的高度 */
  lineHeight?: number
  /** 内容变化时重置折叠状态 */
  contentKey?: string | number
  /** 底部渐隐；带底色的气泡关掉，避免把背景一起淡出 */
  fade?: boolean
}) => {
  const t = useTranslate()
  const [expanded, setExpanded] = useState(false)
  const [overflowing, setOverflowing] = useState(false)
  const contentRef = useRef<HTMLDivElement>(null)

  useLayoutEffect(() => {
    setExpanded(false)
  }, [contentKey])

  useLayoutEffect(() => {
    const element = contentRef.current
    if (!element || !enabled) {
      setOverflowing(false)
      return
    }
    const measure = () => {
      if (!expanded) {
        setOverflowing(element.scrollHeight > element.clientHeight + 2)
      }
    }
    measure()
    if (typeof ResizeObserver === 'undefined') {
      return
    }
    const observer = new ResizeObserver(measure)
    observer.observe(element)
    return () => observer.disconnect()
  }, [contentKey, enabled, expanded])

  const clamped = enabled && !expanded
  return (
    <>
      <div
        ref={contentRef}
        className={clsx(
          className,
          clamped && styles.clamped,
          clamped && overflowing && fade && styles.fade
        )}
        style={
          {
            '--collapse-line-height': `${lineHeight}px`,
            '--collapse-lines': COLLAPSE_LINES,
          } as CSSProperties
        }
      >
        {children}
      </div>
      {overflowing && enabled ? (
        <button
          type="button"
          className={styles.toggle}
          aria-expanded={expanded}
          onClick={(event) => {
            event.stopPropagation()
            setExpanded((value) => !value)
          }}
        >
          <span>{t(expanded ? 'collapseReply' : 'expandReply')}</span>
          <span className={clsx(styles.chevron, expanded && styles.chevronUp)} aria-hidden="true">
            <IconChevronDownOutline14 />
          </span>
        </button>
      ) : null}
    </>
  )
}
