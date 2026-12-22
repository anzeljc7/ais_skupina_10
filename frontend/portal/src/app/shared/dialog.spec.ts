import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Dialog } from './dialog';

@Component({
  imports: [Dialog],
  template: `<app-dialog (closed)="closed.set(true)"><input type="checkbox" /></app-dialog>`,
})
class Host {
  readonly closed = signal(false);
}

describe('Dialog', () => {
  it('a checkbox inside can be ticked; only a click on the backdrop closes', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const checkbox = el.querySelector('input') as HTMLInputElement;
    checkbox.click();
    expect(checkbox.checked).toBe(true);
    expect(fixture.componentInstance.closed()).toBe(false);
    (el.querySelector('.modal-backdrop') as HTMLElement).click();
    expect(fixture.componentInstance.closed()).toBe(true);
  });
});
