import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideFakeAuth } from '../../../testing/fake-auth';
import { DraftService } from '../../core/draft.service';
import { provideSimulatedBackend } from '../../core/sim/provide';
import { NewApplicationWizard } from './wizard';

describe('NewApplicationWizard', () => {
  const render = async (signedIn: boolean) => {
    sessionStorage.clear();
    const { auth, provider } = provideFakeAuth(signedIn ? undefined : null);
    TestBed.configureTestingModule({
      imports: [NewApplicationWizard],
      providers: [provider, provideRouter([]), provideSimulatedBackend()],
    });
    const fixture = TestBed.createComponent(NewApplicationWizard);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const click = async (action: string) => {
      (el.querySelector(`[data-action="${action}"]`) as HTMLElement).click();
      await fixture.whenStable();
    };
    const button = (action: string) => el.querySelector(`[data-action="${action}"]`) as HTMLButtonElement;
    return { fixture, el, click, button, auth, drafts: TestBed.inject(DraftService) };
  };

  it('shows the deductible only for casco', async () => {
    const { el, fixture } = await render(true);
    expect(el.querySelector('.segmented')).toBeNull();
    (el.querySelector('input[value="AO+KASKO"]') as HTMLInputElement).dispatchEvent(new Event('change'));
    await fixture.whenStable();
    expect(el.querySelectorAll('.segmented .option').length).toBe(3);
  });

  it('needs the text before step 3 and the registration certificate before step 4', async () => {
    const { el, click, button, drafts, fixture } = await render(true);
    await click('wizard-next');
    expect(button('wizard-next').disabled).toBe(true);
    const text = el.querySelector('textarea') as HTMLTextAreaElement;
    text.value = 'Prosim za zavarovanje.';
    text.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(button('wizard-next').disabled).toBe(false);
    await click('wizard-next');
    expect(el.textContent).toContain('Prometno dovoljenje');
    expect(button('wizard-next').disabled).toBe(true);
    await drafts.setFile('prometno_dovoljenje', new File(['%PDF'], 'pd.pdf', { type: 'application/pdf' }));
    await fixture.whenStable();
    expect(button('wizard-next').disabled).toBe(false);
  });

  it('a guest is asked to sign in or register on submit; the draft goes along', async () => {
    const { el, click, drafts, fixture, auth } = await render(false);
    drafts.update({ step: 4, text: 'Golf', truthful: true });
    await drafts.setFile('prometno_dovoljenje', new File(['%PDF'], 'pd.pdf', { type: 'application/pdf' }));
    await fixture.whenStable();
    expect(el.textContent).toContain('Potrdila o škodnem dogajanju niste dodali');
    await click('submit-application');
    expect(el.textContent).toContain('Za oddajo se prijavite ali ustvarite račun');
    await click('register-and-submit');
    expect(auth.register).toHaveBeenCalledWith({ returnUrl: '/nova', submitDraft: true });
  });
});
