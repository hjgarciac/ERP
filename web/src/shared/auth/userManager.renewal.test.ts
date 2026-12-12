import { UserManager, type User } from 'oidc-client-ts';
import { renewAccessToken, userManager } from './userManager';

it('las renovaciones simultáneas usan una sola vez el refresh token (Keycloak lo rota y rechaza reutilizarlo)', async () => {
  let finish: (user: User) => void = () => undefined;
  const signin = vi
    .spyOn(UserManager.prototype, 'signinSilent')
    .mockImplementation(() => new Promise<User>((resolve) => (finish = resolve)));

  const renewals = [renewAccessToken(), renewAccessToken(), userManager.signinSilent()];
  finish({ access_token: 'nuevo' } as User);

  expect(await renewals[0]).toBe('nuevo');
  expect(await renewals[1]).toBe('nuevo');
  await renewals[2];
  expect(signin).toHaveBeenCalledTimes(1);

  // Terminada, la siguiente renovación es otra.
  const next = renewAccessToken();
  finish({ access_token: 'otro' } as User);
  expect(await next).toBe('otro');
});
