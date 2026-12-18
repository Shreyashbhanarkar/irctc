import AsyncStorage from '@react-native-async-storage/async-storage'
import Constants from 'expo-constants'

const KEY = 'rb_server_url'
export const DEFAULT_SERVER = (Constants.expoConfig?.extra?.apiUrl ?? '').replace(/\/+$/, '')

let server = DEFAULT_SERVER

export function serverUrl() {
  return server
}

export async function loadServerUrl() {
  const saved = await AsyncStorage.getItem(KEY)
  if (saved) server = saved
  return server
}

export async function saveServerUrl(url) {
  const clean = url.trim().replace(/\/+$/, '')
  if (!/^https?:\/\/[^\s]+$/i.test(clean)) throw new Error('Enter a full address starting with https://')
  server = clean
  await AsyncStorage.setItem(KEY, clean)
  return clean
}
