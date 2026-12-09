import clsx from 'clsx'
import { useLayoutEffect, useRef, useState, type CSSProperties, type ReactNode } from 'react'
import { useTranslate } from '../../i18n/index.js'
import { IconChevronDownOutline14 } from '../base/icons.js'
import { findScrollContainer, useStopFollowing } from './scrollContext.js'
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
  const stopFollowing = useStopFollowing()
  const [expanded, setExpanded] = useState(false)
  const [overflowing, setOverflowing] = useState(false)
  const contentRef = useRef<HTMLDivElement>(null)
  /** 展开前记下内容顶部在滚动容器里的位置，展开后把它放回原处 */
  const anchorRef = useRef<{ scroll: HTMLElement; top: number } | null>(null)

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

  // 展开会把内容撑高：先停止「跟随底部」，再把内容顶部锚回原位，
  // 否则消息列表回到底部，视野落在展开后文本的结尾。
  useLayoutEffect(() => {
    const anchor = anchorRef.current
    if (!anchor) {
      return
    }
    anchorRef.current = null
    const element = contentRef.current
    if (!element) {
      return
    }
    const top =
      element.getBoundingClientRect().top -
      anchor.scroll.getBoundingClientRect().top +
      anchor.scroll.scrollTop
    const delta = top - anchor.top
    if (Math.abs(delta) > 0.5) {
      anchor.scroll.scrollTop += delta
    }
  }, [expanded])

  const toggle = () => {
    if (!expanded) {
      stopFollowing()
      const element = contentRef.current
      const scroll = findScrollContainer(element)
      if (element && scroll) {
        anchorRef.current = {
          scroll,
          top:
            element.getBoundingClientRect().top -
            scroll.getBoundingClientRect().top +
            scroll.scrollTop,
        }
      }
    }
    setExpanded((value) => !value)
  }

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
            toggle()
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
