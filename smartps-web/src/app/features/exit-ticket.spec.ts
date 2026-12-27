import { TestBed } from '@angular/core/testing';
import { Api } from '../api/api';
import { receiveParkingTicket, lockMyVehicle } from '../api/functions';
import { ExitTicketPanel, ReceiveTicketPage } from './exit-ticket';

describe('Exit tickets', () => {
  const invoke = vi.fn();
  beforeEach(() => {
    invoke.mockReset();
    TestBed.configureTestingModule({ providers: [{ provide: Api, useValue: { invoke } }] });
  });
  afterEach(() => {
    vi.restoreAllMocks();
    history.replaceState(null, '', '/');
  });

  it('exchanges the fragment once and offers a local PNG', async () => {
    const code = 'A'.repeat(64);
    history.replaceState(null, '', '/receive-ticket#' + code);
    invoke.mockResolvedValue({
      plate: '59X112345',
      entered: '2026-12-26T03:00:00Z',
      vehicleType: 'Bike',
      png: 'AA==',
    });
    const fixture = TestBed.createComponent(ReceiveTicketPage);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(location.hash).toBe('');
    expect(invoke).toHaveBeenCalledExactlyOnceWith(receiveParkingTicket, { body: { code } });
    const link = fixture.nativeElement.querySelector('a');
    expect(link.download).toBe('SmartPS-59X112345.png');
    expect(link.href).toBe('data:image/png;base64,AA==');
  });

  it('offers only sharing when the phone can share files', async () => {
    const share = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal('navigator', { canShare: () => true, share });
    history.replaceState(null, '', '/receive-ticket#' + 'B'.repeat(64));
    invoke.mockResolvedValue({ plate: '51F76133', entered: '2026-12-27T03:00:00Z', png: 'AA==' });
    const fixture = TestBed.createComponent(ReceiveTicketPage);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('a')).toBeNull();
    fixture.nativeElement.querySelector('button').click();
    expect(share.mock.calls[0][0].files[0].name).toBe('SmartPS-51F76133.png');
    vi.unstubAllGlobals();
  });

  it('does not submit a missing claim token', () => {
    TestBed.createComponent(ReceiveTicketPage);
    expect(invoke).not.toHaveBeenCalled();
  });

  it('removes a monthly QR when the owner locks the vehicle', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    invoke.mockResolvedValue({ png: 'AA==' });
    const fixture = TestBed.createComponent(ExitTicketPanel);
    fixture.componentRef.setInput('id', 7);
    fixture.componentRef.setInput('monthly', true);
    fixture.detectChanges();
    fixture.nativeElement.querySelector('button').click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('img')).toBeTruthy();
    fixture.nativeElement.querySelector('.danger').click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(invoke).toHaveBeenLastCalledWith(lockMyVehicle, { id: 7 });
    expect(fixture.nativeElement.querySelector('img')).toBeNull();
  });
});
