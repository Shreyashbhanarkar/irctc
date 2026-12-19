import { useEffect, useState } from 'react'
import { Ionicons } from '@expo/vector-icons'
import { StatusBar } from 'expo-status-bar'
import { DefaultTheme, NavigationContainer } from '@react-navigation/native'
import { createNativeStackNavigator } from '@react-navigation/native-stack'
import { createBottomTabNavigator } from '@react-navigation/bottom-tabs'
import { SafeAreaProvider } from 'react-native-safe-area-context'
import { AuthProvider, useAuth } from './src/auth'
import { loadServerUrl } from './src/config'
import { colors } from './src/theme'
import { Loading } from './src/ui'
import SearchScreen from './src/screens/SearchScreen'
import ResultsScreen from './src/screens/ResultsScreen'
import TrainScreen from './src/screens/TrainScreen'
import BookScreen from './src/screens/BookScreen'
import BookingScreen from './src/screens/BookingScreen'
import BookingsScreen from './src/screens/BookingsScreen'
import PayScreen from './src/screens/PayScreen'
import QueueScreen from './src/screens/QueueScreen'
import PnrScreen from './src/screens/PnrScreen'
import AccountScreen from './src/screens/AccountScreen'
import { LoginScreen, RegisterScreen } from './src/screens/AuthScreens'

const Stack = createNativeStackNavigator()
const Tab = createBottomTabNavigator()

const theme = { ...DefaultTheme, colors: { ...DefaultTheme.colors, primary: colors.navy, background: colors.bg } }
const header = { headerStyle: { backgroundColor: colors.navy }, headerTintColor: '#fff', headerTitleStyle: { fontWeight: '700' } }

const ICONS = { Search: 'train', Bookings: 'ticket', PNR: 'search', Account: 'person-circle' }

function Tabs() {
  return (
    <Tab.Navigator
      screenOptions={({ route }) => ({
        ...header,
        tabBarActiveTintColor: colors.navy,
        tabBarInactiveTintColor: colors.muted,
        tabBarIcon: ({ color, focused, size }) => <Ionicons name={focused ? ICONS[route.name] : `${ICONS[route.name]}-outline`} size={size} color={color} />,
        tabBarStyle: { height: 62, paddingTop: 6, paddingBottom: 8, borderTopColor: colors.line },
        tabBarLabelStyle: { fontSize: 11, fontWeight: '600' },
      })}
    >
      <Tab.Screen name="Search" component={SearchScreen} options={{ headerShown: false, title: 'Book' }} />
      <Tab.Screen name="Bookings" component={BookingsScreen} options={{ title: 'My bookings' }} />
      <Tab.Screen name="PNR" component={PnrScreen} options={{ title: 'PNR status' }} />
      <Tab.Screen name="Account" component={AccountScreen} />
    </Tab.Navigator>
  )
}

function Root() {
  const { ready } = useAuth()
  if (!ready) return <Loading label="Starting RailBook…" />
  return (
    <NavigationContainer theme={theme}>
      <StatusBar style="light" />
      <Stack.Navigator screenOptions={header}>
        <Stack.Screen name="Home" component={Tabs} options={{ headerShown: false }} />
        <Stack.Screen name="Results" component={ResultsScreen} options={({ route }) => ({ title: route.params.title ?? 'Trains' })} />
        <Stack.Screen name="Train" component={TrainScreen} options={({ route }) => ({ title: `${route.params.train} · ${route.params.class}` })} />
        <Stack.Screen name="Book" component={BookScreen} options={{ title: 'Passenger details' }} />
        <Stack.Screen name="Booking" component={BookingScreen} options={{ title: 'Booking' }} />
        <Stack.Screen name="Pay" component={PayScreen} options={{ title: 'Payment' }} />
        <Stack.Screen name="Queue" component={QueueScreen} options={{ title: 'Waiting room', headerBackVisible: false }} />
        <Stack.Screen name="Login" component={LoginScreen} options={{ title: 'Sign in', presentation: 'modal' }} />
        <Stack.Screen name="Register" component={RegisterScreen} options={{ title: 'Create account', presentation: 'modal' }} />
      </Stack.Navigator>
    </NavigationContainer>
  )
}

export default function App() {
  const [serverReady, setServerReady] = useState(false)
  useEffect(() => {
    loadServerUrl().finally(() => setServerReady(true))
  }, [])
  return (
    <SafeAreaProvider>
      <AuthProvider>{serverReady ? <Root /> : <Loading />}</AuthProvider>
    </SafeAreaProvider>
  )
}
