import { useTranslation } from 'react-i18next';
import { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import './ui.css';
import { Icon } from '../../app/Icon';

export interface ActionMenuItem {
  label: string;
  onClick: () => void;
  danger?: boolean;
  disabled?: boolean;
  help?: string;
  /** Secondary text shown under the label, for example why the item is disabled. */
  detail?: string;
}

export interface ActionMenuProps {
  items: ActionMenuItem[];
  label?: string;
  /** Trigger icon name; defaults to the overflow (more) icon. */
  icon?: string;
  disabled?: boolean;
  /** Open above the trigger, for triggers near the bottom of the viewport. */
  placement?: 'below' | 'above';
}

/**
 * A portaled row-action menu. The menu is rendered into document.body and positioned under its trigger so
 * it never clips inside an overflow container, and it closes on outside click, Escape, scroll, or resize.
 */
export function ActionMenu({ items, label, icon = 'more', disabled = false, placement = 'below' }: ActionMenuProps): JSX.Element {
  const { t } = useTranslation();
  const menuLabel = label ?? t('common.actions');
  const menuRef = useRef<HTMLDivElement>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const [open, setOpen] = useState<boolean>(false);
  const [coords, setCoords] = useState<{ top: number; left: number }>({ top: 0, left: 0 });

  useEffect(() => {
    if (!open) return;

    const close = (): void => setOpen(false);
    const onKey = (event: KeyboardEvent): void => {
      if (event.key === 'Escape') { setOpen(false); triggerRef.current?.focus(); }
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
        event.preventDefault();
        const buttons = Array.from(menuRef.current?.querySelectorAll<HTMLButtonElement>('button:not(:disabled)') ?? []);
        const index = buttons.indexOf(document.activeElement as HTMLButtonElement);
        buttons[(index + (event.key === 'ArrowDown' ? 1 : -1) + buttons.length) % buttons.length]?.focus();
      }
    };
    const onDocClick = (event: MouseEvent): void => {
      if (triggerRef.current && !triggerRef.current.contains(event.target as Node) && !menuRef.current?.contains(event.target as Node)) setOpen(false);
    };

    const reposition = (): void => {
      const rect=triggerRef.current?.getBoundingClientRect();
      if(!rect) return;
      if(placement==='above') { const height=menuRef.current?.offsetHeight ?? 0; setCoords({top:Math.max(8,rect.top-height-4),left:Math.max(8,Math.min(rect.left,window.innerWidth-(menuRef.current?.offsetWidth ?? 168)-8))}); return; }
      setCoords({top:Math.min(rect.bottom+4,window.innerHeight-100),left:Math.max(8,Math.min(rect.right-160,window.innerWidth-168))});
    };
    menuRef.current?.querySelector<HTMLButtonElement>('button:not(:disabled)')?.focus({preventScroll:true});
    reposition();
    window.addEventListener('scroll', reposition, true);
    window.addEventListener('resize', close);
    window.addEventListener('keydown', onKey);
    document.addEventListener('mousedown', onDocClick);
    return () => {
      window.removeEventListener('scroll', reposition, true);
      window.removeEventListener('resize', close);
      window.removeEventListener('keydown', onKey);
      document.removeEventListener('mousedown', onDocClick);
    };
  }, [open, placement]);

  const toggle = (): void => {
    const rect = triggerRef.current?.getBoundingClientRect();
    if (rect) setCoords({ top: rect.bottom + 4, left: Math.max(8, rect.right - 160) });
    setOpen((prev) => !prev);
  };

  return (
    <>
      <button ref={triggerRef} type="button" className="sa-btn sa-btn--ghost" onClick={toggle} aria-label={menuLabel} title={menuLabel} aria-haspopup="menu" aria-expanded={open} disabled={disabled}>
        <Icon name={icon} />
      </button>
      {open
        ? createPortal(
            <div ref={menuRef} className="sa-menu" role="menu" aria-label={menuLabel} style={{ top: coords.top, left: coords.left }}>
              {items.map((item) => (
                <button
                  key={item.label}
                  type="button"
                  role="menuitem"
                  title={item.help}
                  className={`sa-menu__item ${item.danger ? 'sa-menu__item--danger' : ''}`}
                  disabled={item.disabled}
                  onClick={() => {
                    setOpen(false);
                    item.onClick();
                  }}
                >
                  {item.detail ? <span className="sa-menu__label">{item.label}<small className="sa-menu__detail">{item.detail}</small></span> : item.label}
                </button>
              ))}
            </div>,
            document.body,
          )
        : null}
    </>
  );
}
