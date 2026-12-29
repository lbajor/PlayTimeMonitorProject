import asyncio
import json
import sys
import os
from datetime import datetime, timedelta
from urllib.parse import urlsplit
from zoneinfo import ZoneInfo

import aiohttp

from pynintendoparental import NintendoParental
from pynintendoparental.authenticator import Authenticator


TIMEZONE = "Europe/Warsaw"


def log(message):
    print(message, file=sys.stderr)


async def authenticate(session, login=False):
    if not login:
        session_token = os.environ.get("NINTENDO_SESSION_TOKEN", "").strip()

        if not session_token:
            raise RuntimeError(
                "NINTENDO_SESSION_TOKEN is not set. Run with --login first."
            )

        auth = Authenticator(
            session_token=session_token,
            client_session=session,
        )
        await auth.async_complete_login(use_session_token=True)
        return auth

    auth = Authenticator(client_session=session)

    log("Open this URL in your browser:")
    log(auth.login_url)
    log("Paste the copied redirect URL:")
    response_url = input().strip()

    # Temporary workaround for the malformed element observed during login.
    parts = urlsplit(response_url).fragment.split("&")
    valid_parts = [part for part in parts if "=" in part]
    redirect_base = response_url.split("#", 1)[0]
    cleaned_url = redirect_base + "#" + "&".join(valid_parts)

    await auth.async_complete_login(cleaned_url)

    if not auth.session_token:
        raise ValueError("Nintendo did not return a session token.")

    print(auth.session_token)

    return auth


async def main():
    login = "--login" in sys.argv

    async with aiohttp.ClientSession() as session:
        auth = await authenticate(session, login)

        if login:
            return

        nintendo = NintendoParental(
            auth,
            timezone=TIMEZONE,
            lang="en-GB",
        )
        await nintendo.discover_devices()

        today = datetime.now(ZoneInfo(TIMEZONE)).date()
        start_date = today - timedelta(days=30)

        records = []

        for device in nintendo.devices.values():
            await device.update()
            log(f"Console: {device.name}")

            summaries = sorted(
                (
                    summary for summary in device.daily_summaries
                    if start_date.isoformat() <= summary["date"] <= today.isoformat()
                ),
                key=lambda summary: summary["date"],
            )

            for summary in summaries:
                for player in summary["players"]:
                    for game in player["playedGames"]:
                        meta = game["meta"]
                        records.append({
                            "platform": "switch",
                            "playerId": player["profile"]["nsaId"],
                            "playerName": player["profile"]["nickname"],
                            "externalId": meta["applicationId"],
                            "title": meta["title"],
                            "imageUrl": (meta.get("imageUri") or {}).get("medium"),
                            "date": summary["date"],
                            "minutes": game["playingTime"],
                        })

        print(json.dumps(
            {"sessionToken": auth.session_token, "records": records},
            ensure_ascii=False,
        ))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")

    try:
        asyncio.run(main())
    except Exception as error:
        log(f"{type(error).__name__}: {error}")
        sys.exit(1)