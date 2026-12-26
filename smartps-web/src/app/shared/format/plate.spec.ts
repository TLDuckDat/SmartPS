import { formatPlate } from './format';

describe('formatPlate', () => {
  it.each([
    ['51K-572.78', '51K-572.78'],
    ['51K57278', '51K-572.78'],
    ['81P4 67946', '81P4-679.46'],
    ['59f-569.98', '59F-569.98'],
    ['59-T1 082.64', '59T1-082.64'],
    ['59F1-2345', '59F1-2345'],
    ['50LD12345', '50LD-123.45'],
    ['NG-123', 'NG-123'],
    [null, ''],
  ])('%s -> %s', (raw, expected) => {
    expect(formatPlate(raw)).toBe(expected);
  });
});
