// <smg-select-panel>: places the open SmgSelect list against the viewport, so a parent that hides its
// overflow (a grid, a card, a dialog) cannot cut it off. Opens upwards when there is no room below.
customElements.define('smg-select-panel', class extends HTMLElement {
  connectedCallback() {
    this.place = () => {
      const trigger = this.parentElement?.querySelector('.smg-select__trigger');
      if (!trigger) return;
      const box = trigger.getBoundingClientRect();
      const width = document.documentElement.clientWidth, height = document.documentElement.clientHeight;
      const gap = 6, edge = 8;
      const style = this.style;

      style.position = 'fixed';
      style.right = style.bottom = 'auto';
      style.minWidth = `${box.width}px`;
      if (!this.classList.contains('smg-select__panel--auto')) style.width = `${box.width}px`;

      const left = this.classList.contains('smg-select__panel--end') ? box.right - this.offsetWidth : box.left;
      style.left = `${Math.max(edge, Math.min(left, width - this.offsetWidth - edge))}px`;

      const up = box.bottom + gap + this.offsetHeight > height - edge && box.top > height - box.bottom;
      style.top = `${up ? Math.max(edge, box.top - gap - this.offsetHeight) : box.bottom + gap}px`;
    };
    // The options are in place once the current render is done, still before the first paint.
    queueMicrotask(this.place);
    addEventListener('scroll', this.place, true);
    addEventListener('resize', this.place);
  }

  disconnectedCallback() {
    removeEventListener('scroll', this.place, true);
    removeEventListener('resize', this.place);
  }
});
