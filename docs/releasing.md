# Versioning & Release Guide

All repositories built on **FullStackTemplate** publish production Docker images (and companion SDK packages where present) **only when a Semantic Versioning Git tag (`v*.*.*`) is pushed** or when a build is triggered manually via **Actions -> Workflow dispatch**.

Pushing or merging commits to `main` does **not** automatically build or overwrite production container images.

---

## What Happens When You Release (`v*.*.*`)

When a tag matching `v*.*.*` (for example `v1.0.0` or `v1.2.3-rc.1`) is pushed:

1. **`Publish Docker Image` (`.github/workflows/docker-publish.yml`)**:
   - Builds the multi-arch container image (`linux/amd64`, `linux/arm64`) and pushes it to **GitHub Container Registry (GHCR)**.
   - Stamps `APP_VERSION` with the Git tag (e.g., `v1.0.0`), which is exposed at `/api/version`, `/version`, and the `X-Api-Version` response header.
   - Generates container tags automatically:
     - **Stable release** (e.g., `v1.0.0`): `:1.0.0`, `:1.0`, `:1`, `:latest`, and `:sha-<short>`.
     - **Pre-release** (e.g., `v1.1.0-rc.1`): `:1.1.0-rc.1` and `:sha-<short>` (**does not** overwrite `:latest`).
   - Automatically creates a **GitHub Release** with generated release notes once the image push succeeds (if one was not already created in the GitHub UI).
2. **Companion Package Workflows (Repository-Specific, e.g., Lenser)**:
   - Repositories with publishable libraries (such as `Lenser`'s `.github/workflows/packages-publish.yml`) trigger on the same `v*.*.*` tag push to publish version-matched NuGet packages, npm packages, and companion agent images.

---

## How to Cut a New Release

You can release either from your terminal using Git (**Option 1**) or directly from the GitHub web interface (**Option 2**). Both create a `v*.*.*` tag and trigger the exact same single pipeline run.

### Option 1: From the Terminal (Git CLI — Recommended)

1. Make sure you are on an up-to-date, clean `main` branch:

   ```powershell
   git checkout main
   git pull origin main
   ```

2. Check the most recent release tag so you pick the right next version:

   ```powershell
   git fetch --tags
   git tag -l --sort=-v:refname
   ```

3. Create an annotated tag and push **that tag** to GitHub:

   ```powershell
   git tag -a v1.0.0 -m "Release v1.0.0"
   git push origin v1.0.0
   ```

> [!NOTE]
> Regular `git push` (without a tag name or `--tags`) pushes commits only and will **not** accidentally trigger a release.

### Option 2: From the GitHub Web UI

1. Open the repository on GitHub and click **Releases** in the right sidebar (or open `/releases`).
2. Click **Draft a new release**.
3. Click **Choose a tag**, type the new version (for example `v1.0.0`), and select **Create new tag: v1.0.0 on publish**.
4. Ensure the target branch is **`main`**.
5. Click **Generate release notes** (and edit the summary if desired).
6. Check **Set as a pre-release** if using a suffix such as `-rc.1` or `-beta.1`.
7. Click **Publish release**.

> [!TIP]
> Because publishing a new tag in the GitHub Releases UI pushes `refs/tags/v*.*.*`, the workflow runs automatically and skips creating a duplicate GitHub Release.

---

## Semantic Versioning (`vMAJOR.MINOR.PATCH`)

| Version Change       | Example              | When to Use                                                             |
| :------------------- | :------------------- | :---------------------------------------------------------------------- |
| **Patch** (`+0.0.1`) | `v1.0.0` -> `v1.0.1` | Bug fixes, UI polish, security/dependency patches, no breaking changes. |
| **Minor** (`+0.1.0`) | `v1.0.1` -> `v1.1.0` | New backwards-compatible features or new endpoints/views.               |
| **Major** (`+1.0.0`) | `v1.1.0` -> `v2.0.0` | Breaking schema/API changes or major milestone releases.                |
| **Pre-release**      | `v1.2.0-rc.1`        | Release candidates/testing builds that should **not** move `:latest`.   |

Always prefix Git tags with a lowercase `v` (e.g., `v1.0.0`, **not** `1.0.0`), because the release workflows watch `'v*.*.*'`.

---

## Using Version Tags in Docker Compose / TrueNAS

- **Track all stable releases automatically** (recommended for homelabs):
  ```yaml
  image: ghcr.io/tylersmart/<repo>:latest
  ```
- **Pin a major or minor line** (receives patch/minor updates without jumping major versions):
  ```yaml
  image: ghcr.io/tylersmart/<repo>:1
  # or
  image: ghcr.io/tylersmart/<repo>:1.0
  ```
- **Pin an exact immutable release**:
  ```yaml
  image: ghcr.io/tylersmart/<repo>:1.0.0
  ```

---

## Manual Builds & Fixing Tag Mistakes

- **Manual test build without a release tag**: Open **Actions -> Publish Docker Image -> Run workflow** on GitHub (`workflow_dispatch`). Running it on `main` builds and pushes `:latest` and `:sha-<short>`.
- **Tagged the wrong commit before pushing**:
  ```powershell
  git tag -d v1.0.0
  ```
- **Already pushed a broken tag**: Avoid moving an existing public release tag if anything may already have pulled it—fix the issue on `main` and cut the next patch tag (e.g., `v1.0.1`) instead.
