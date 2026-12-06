import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  effect,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { BarChart, LineChart } from 'echarts/charts';
import { GridComponent, LegendComponent, TooltipComponent } from 'echarts/components';
import { ECharts, EChartsCoreOption, init, use } from 'echarts/core';
import { CanvasRenderer } from 'echarts/renderers';

// Tree-shaken ECharts: only what the console draws.
use([LineChart, BarChart, GridComponent, TooltipComponent, LegendComponent, CanvasRenderer]);

/**
 * Apache ECharts host. The canvas is hidden from assistive technology; `ariaLabel` carries a text summary
 * and every chart in the console sits next to the same numbers in text (metric tiles, tables, tooltips).
 */
@Component({
  selector: 'aeg-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block w-full', '[style.height.px]': 'height()' },
  template: `<div #canvas class="size-full" role="img" [attr.aria-label]="ariaLabel()"></div>`,
})
export class Chart {
  readonly option = input.required<EChartsCoreOption>();
  readonly ariaLabel = input.required<string>();
  readonly height = input(240);

  private readonly canvas = viewChild.required<ElementRef<HTMLDivElement>>('canvas');
  private readonly instance = signal<ECharts | null>(null);

  constructor() {
    const destroyRef = inject(DestroyRef);

    afterNextRender(() => {
      const element = this.canvas().nativeElement;
      const chart = init(element, undefined, { renderer: 'canvas' });
      const observer = new ResizeObserver(() => chart.resize());
      observer.observe(element);
      this.instance.set(chart);

      destroyRef.onDestroy(() => {
        observer.disconnect();
        chart.dispose();
      });
    });

    effect(() => {
      const chart = this.instance();
      const option = this.option();
      chart?.setOption(option, { notMerge: true });
    });
  }
}
