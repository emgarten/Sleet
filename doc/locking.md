# Feed locking

Sleet takes a lock on the feed before a command reads or changes it, so that two clients never write to the same feed at once. If another client has the lock, Sleet waits until it's free. This page explains how the lock works on each storage type, and how to remove a lock that was left behind.

## How the lock works

Every command that works with a feed takes the lock, except `init`, and `download` with `--no-lock`. NuGet clients don't use the lock. They can read the feed at any time, even during a push. See [what a push does](how-it-works.md#what-a-push-does).

When a command starts, Sleet writes a short message into the lock: `Push of {id} {version}` for a push, or the command name, such as `Delete` or `Recreate`. Sleet also writes the time, and on local and Amazon S3 feeds, a lock id that's new for every command. Another client that finds the lock prints the message and how long ago the lock was taken. On local and Amazon S3 feeds, it also prints how to remove the lock. For a local feed, it looks like this:

```text
Waiting to obtain feed lock. Feed is locked by: Push of My.Package 1.0.0 since: 2025-01-15T18:04:12.3456789Z (2h 5m ago). Run 'sleet unlock --lock-id 0f8fad5b-d9cb-469f-a165-70867728950e' or delete .lock to forcibly unlock the feed.
```

Sleet tries again every 30 seconds, or every 200 milliseconds for a local feed, and prints the message again every 5 minutes. If the lock holder uses a Sleet version that doesn't write a message, the output says `Client holding the lock did not provide a message, it may be using an older version of Sleet.` Locks taken by Sleet 7.x and earlier don't have a lock id, so the message shows `sleet unlock` without `--lock-id`.

On local and Amazon S3 feeds, Sleet removes the lock when the command ends only if the lock still has the id that Sleet wrote. If the lock was removed while the command ran, for example with [unlock](commands.md#unlock), Sleet warns `The feed lock {path} was removed while this client held it.` If another client has taken the lock since then, the warning says the lock `was replaced by another client`, and Sleet leaves that client's lock in place. Both warnings end with `Another client may have changed the feed at the same time, run 'sleet validate' to check the feed.`

## Wait time

By default, Sleet waits for the lock forever. To stop after a while, set `feedLockTimeoutMinutes` in the [global settings](client-settings.md#global-settings):

```json
{
  "config": {
    "feedLockTimeoutMinutes": 10
  },
  "sources": []
}
```

When the time runs out, Sleet fails with `Unable to obtain a lock on the feed. Try again later.` On local and Amazon S3 feeds, the error also says how to remove the lock. With a value of `0`, Sleet tries once and fails right away if the feed is locked.

In CI, it's better to run one publish job at a time than to have jobs wait on each other. See [concurrency](ci-server.md#concurrency).

## Azure locks

On Azure, Sleet takes a lease on a blob named `feedlock` in the feed folder. The lease lasts 60 seconds, and Sleet renews it every 15 seconds while the command runs. The lock message goes in a blob named `feedlock-message`.

When the command ends, Sleet releases the lease and deletes `feedlock-message`. The `feedlock` blob stays in the container, and that's expected.

If Sleet stops without releasing the lease, the lease runs out within a minute, and the next command gets the lock. You never need to remove an Azure lock by hand.

If Sleet can't renew the lease, for example after a network problem, it warns `Failed to renew lock on feed. If another client takes the lock conflicts could occur.`

Each feed in a sub folder of a container has its own lock.

## Amazon S3 locks

On Amazon S3, the lock is an object named `.feedlock` at the root of the bucket. It holds the lock message, the time, and the lock id. Sleet creates it with a conditional write, `If-None-Match: *`, so when two clients try to take the lock at the same moment, only one of them gets it. Sleet deletes `.feedlock` when the command ends.

Things to know about S3 locks:

- There's one lock per bucket. Feeds in sub folders of the same bucket share it, so a push to one of them waits for a push to another.
- The lock doesn't expire. If Sleet stops before it deletes `.feedlock`, for example because the CI job was canceled, the next commands wait forever. See [remove a stuck lock](#remove-a-stuck-lock).
- Sleet needs `s3:ListBucket`, `s3:GetObject`, `s3:PutObject`, and `s3:DeleteObject` for the lock. Without `s3:DeleteObject`, Sleet warns `Unable to clean up lock` at the end of a command, and the lock stays.
- Sleet 7.x and earlier check that `.feedlock` doesn't exist, then write it without a conditional write. A 7.x client and a newer client that start at the same moment could both get the lock. Run one publish job at a time, or upgrade every client that writes to the feed.

Some [S3-compatible](s3-compatible.md#feed-locks) services don't support conditional writes:

- With `provider` set to `gcs`, Sleet doesn't use conditional writes, because the Cloud Storage XML API ignores them. Two clients that start at the same moment could both get the lock.
- If a service rejects the conditional write, Sleet writes the lock without it, and logs `my-bucket-feed does not support conditional writes. Two clients that update the feed at the same time may both get the lock.`
- A service that ignores the conditional write lets two clients get the lock, the same as Cloud Storage. Test the lock with two clients before you rely on it.

On these services, run one publish job at a time.

## Local folder locks

For a local feed, the lock is a file named `.lock` in the feed folder. Sleet creates it only if it doesn't exist, so two clients can't both get it. The file holds the lock message, the time, the lock id, and the process id. Sleet deletes it when the command ends.

If Sleet stops before it deletes `.lock`, the next commands wait forever. See [remove a stuck lock](#remove-a-stuck-lock).

## Remove a stuck lock

Only remove a lock when you're sure no Sleet command is running against the feed. Check the message and the time that Sleet prints, and check your CI jobs. Removing the lock of a running command can break the feed.

On local and Amazon S3 feeds, remove the lock with [unlock](commands.md#unlock). It prints the lock, then removes it:

```bash
sleet unlock
```

```text
Lock file: my-bucket-feed/.feedlock
Message: Push of My.Package 1.0.0
Created: 2025-01-15 18:04:12Z (2h 5m ago)
Lock id: 0f8fad5b-d9cb-469f-a165-70867728950e
Removed the feed lock. If the client holding it stopped while it was updating the feed, run 'sleet validate' to check the feed.
```

To remove only the lock that a waiting command reported, run the command from its message, with the lock id. If another client took the lock since then, `unlock` leaves that lock in place:

```bash
sleet unlock --lock-id 0f8fad5b-d9cb-469f-a165-70867728950e
```

In scripts and scheduled jobs, use `--older-than` to remove the lock only if it was taken more than that many minutes ago. Choose a value longer than any Sleet command takes on your feed, so that `unlock` never removes the lock of a command that's still running:

```bash
sleet unlock --older-than 120
```

You can also delete the lock file yourself:

- **Local folder**: delete `.lock` from the feed folder.
- **Amazon S3**: delete `.feedlock` from the bucket root:

  ```bash
  aws s3 rm s3://my-bucket-feed/.feedlock
  ```

- **Azure**: there's no lock file to remove. Wait a minute for the lease to run out. If Sleet still waits, another client is running.

After a command was stopped partway, run [validate](commands.md#validate) to check the feed.
