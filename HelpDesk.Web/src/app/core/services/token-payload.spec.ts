import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { AuthService, readTokenPayload } from './auth.service';

function encodeSegment(obj: unknown): string {
  return btoa(JSON.stringify(obj)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

function jwtWithExp(expSeconds: number): string {
  return `${encodeSegment({ alg: 'HS256', typ: 'JWT' })}.${encodeSegment({ sub: 'u-1', exp: expSeconds })}.sig`;
}

/** Regression tests for the consolidated JWT payload decoder (REG-01 part C). */
describe('readTokenPayload', () => {
  it('decodes a base64url payload that has no padding', () => {
    const payload = readTokenPayload(jwtWithExp(1_900_000_000));
    expect(payload).toEqual({ sub: 'u-1', exp: 1_900_000_000 });
  });

  it('reports a token without three segments as not-jwt', () => {
    expect(readTokenPayload('only-one-segment')).toBe('not-jwt');
    expect(readTokenPayload('two.segments')).toBe('not-jwt');
  });

  it('reports a payload that is not valid base64 JSON as undecodable', () => {
    expect(readTokenPayload('header.%%%not-base64%%%.sig')).toBe('undecodable');
  });

  it('reports a JSON null payload as undecodable', () => {
    const nullPayload = `${encodeSegment({ alg: 'none' })}.${encodeSegment(null)}.sig`;
    expect(readTokenPayload(nullPayload)).toBe('undecodable');
  });
});

describe('AuthService token expiry (behaviour preserved after decoder consolidation)', () => {
  let auth: AuthService;

  beforeEach(() => {
    localStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('treats a token that is not a JWT as not expired', () => {
    expect(auth.isTokenExpired('opaque-token')).toBe(false);
  });

  it('treats an undecodable payload as expired', () => {
    expect(auth.isTokenExpired('header.%%%.sig')).toBe(true);
  });

  it('treats a token with a past exp claim as expired', () => {
    const pastSeconds = Math.floor(Date.now() / 1000) - 60;
    expect(auth.isTokenExpired(jwtWithExp(pastSeconds))).toBe(true);
  });

  it('treats a token with a future exp claim as valid', () => {
    const futureSeconds = Math.floor(Date.now() / 1000) + 600;
    expect(auth.isTokenExpired(jwtWithExp(futureSeconds))).toBe(false);
  });

  it('treats a token without a numeric exp claim as not expired', () => {
    const noExp = `${encodeSegment({ alg: 'HS256' })}.${encodeSegment({ sub: 'u-1' })}.sig`;
    expect(auth.isTokenExpired(noExp)).toBe(false);
  });
});
