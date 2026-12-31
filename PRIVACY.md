# Privacy policy

Llama Launcher has no accounts, telemetry, analytics or ads. Its author does not receive any data from the app.

## Local data

Models run on your own computer through llama.cpp. The app and its API listen only on `127.0.0.1`. Settings and the llama.cpp log are stored in `%LOCALAPPDATA%\LlamaLauncher` and are not sent anywhere.

## Connections to GitHub

The app contacts GitHub to look for new versions when it starts and every 6 hours. The request asks for the latest release of this project. It contains no model names, prompts, settings or identifiers, but GitHub can see your IP address and the app name `LlamaLauncher`, as with any web request.

An update is downloaded from GitHub only after you click "Update now".

To turn off the automatic check, clear "Check for updates automatically" in the app. "Check for updates" still works when you click it.

GitHub handles these requests under its [privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement).

## Other software

llama.cpp, the models and the apps you connect to the local API are separate software with their own policies.

## Uninstalling

Uninstall Llama Launcher from Windows Settings > Apps. Settings and logs in `%LOCALAPPDATA%\LlamaLauncher` are kept; delete that folder to remove them.
