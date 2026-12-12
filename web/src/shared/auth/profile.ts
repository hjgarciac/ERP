import { useQueryClient } from '@tanstack/react-query';
import { useEffect } from 'react';
import { meQueryKey, useMe, type CurrentIdentity } from './me';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { changeLanguage } from '@/shared/i18n';
import { matchLanguage, type LanguageCode } from '@/shared/i18n/languages';
import { setRegionalSettings } from '@/shared/i18n/regional';

export interface ProfilePreferences {
  language: string;
  timeZone: string;
}

/** Guarda idioma y zona horaria en el perfil. Al guardarse, useApplyProfile los aplica a la interfaz. */
export function useUpdateProfile() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (preferences: ProfilePreferences, key) =>
      unwrap(api.PUT('/api/v1/me/profile', { body: { ...preferences }, headers: idempotencyHeaders(key) })),
    onSuccess: ({ language, timeZone }) => {
      queryClient.setQueryData<CurrentIdentity>(meQueryKey, (me) => (me ? { ...me, language, timeZone } : me));
    },
  });
}

/** Aplica a la interfaz el idioma y la zona horaria del perfil: son los mismos en cualquier navegador. */
export function useApplyProfile(): void {
  const { data } = useMe();
  const language = data?.language;
  const timeZone = data?.timeZone;
  useEffect(() => {
    if (language) void changeLanguage(matchLanguage([language]));
  }, [language]);
  useEffect(() => {
    if (timeZone) setRegionalSettings({ timeZone });
  }, [timeZone]);
}

/** Cambio rápido de idioma (cabecera y paleta): se aplica al instante y se guarda en el perfil. */
export function useSwitchLanguage(): (language: LanguageCode) => void {
  const { data } = useMe();
  const { mutate } = useUpdateProfile();
  return (language) => {
    void changeLanguage(language);
    if (data && data.language !== language) mutate({ language, timeZone: data.timeZone });
  };
}
