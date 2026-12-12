# RadioTray для Android

Это отдельный нативный Android-клиент; исходное WPF-приложение Windows остаётся в корне репозитория.

Мобильная версия включает библиотеку радиостанций и YouTube, поиск каталога и видео, избранное, громкость и профили эквалайзера, темы, таймер сна и фоновое воспроизведение через системную службу.

Минимальная поддерживаемая версия — Android 7.0 (API 24). Для сборки нужны .NET 10 SDK, Android workload и Android SDK:

```powershell
dotnet build .\Android\RadioTray.Android.csproj --configuration Debug
```

Debug APK создаётся в `Android\bin\Debug\net10.0-android\com.atom1ks.radiotray.apk`.

Системный трей, глобальные горячие клавиши и Windows-установщик обновлений не переносятся на Android. Данные мобильной версии хранятся отдельно в её каталоге приложения.