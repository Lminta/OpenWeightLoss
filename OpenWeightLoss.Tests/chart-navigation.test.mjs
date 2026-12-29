import test from 'node:test';
import assert from 'node:assert/strict';
import { ChartWindow } from '../OpenWeightLoss.Web/wwwroot/chart-navigation.js';

test('centered presets preserve missing dates even on day one and the goal date', () => {
    for (const today of [0, 1, 75, 151, 152]) {
        const view = new ChartWindow(today, 152);
        for (const [preset, radius] of [['1W',3], ['1M',14], ['3M',45]]) {
            view.select(preset);
            assert.deepEqual([view.start, view.end], [today - radius, today + radius]);
        }
        view.select('All');
        assert.deepEqual([view.start, view.end], [0, 152]);
    }
});

test('panning is bounded and Today preserves the zoom level', () => {
    const view = new ChartWindow(52, 152);
    view.move(-100);
    assert.equal(view.start, 0);
    view.move(1000);
    assert.equal(view.end, 152);
    view.center();
    assert.deepEqual([view.start, view.end], [38, 66]);
});

test('zoom follows the pointer and fits the whole plan at the upper limit', () => {
    const view = new ChartWindow(60, 152);
    const anchor = view.start + 0.25 * view.span;
    view.zoom(12, anchor, 0.25);
    assert.equal(view.start + 0.25 * view.span, anchor);
    assert.equal(view.preset, null);
    view.zoom(0, anchor, 0.5);
    assert.equal(view.span, 2);
    view.zoom(200, anchor, 0.5);
    assert.deepEqual([view.start, view.end, view.preset], [0, 152, 'All']);
    view.center();
    assert.equal(view.preset, null);
});

test('a plan shorter than a preset can still scroll to the goal', () => {
    const view = new ChartWindow(0, 17);
    assert.deepEqual([view.start, view.end], [-14, 14]);
    view.move(10);
    assert.equal(view.end, 17);
    view.select('All');
    assert.deepEqual([view.start, view.end], [0, 17]);
});
