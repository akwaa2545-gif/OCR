'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');

const dashboard = readFileSync(join(__dirname, '../OperatorCertificationRecord.Web/Pages/Dashboard.cshtml'), 'utf8');
const reportControls = [
    'openSkillInventoryModal()',
    '#operatorNoSkillModal',
    '#expiryModal',
    '#disqualificationModal',
    'openObsoletedModal()',
    '#resignModal'
];

test('dashboard guests can open every report download control', () => {
    const reportSection = dashboard.slice(
        dashboard.indexOf('<!-- Download Reports -->'),
        dashboard.indexOf('<!-- Individual Training Record Search -->')
    );
    assert.ok(!/@if\s*\(/.test(reportSection), 'the report grid is rendered for guests');
    assert.ok(!reportSection.includes('Sign in to download reports'), 'the report grid has no guest login gate');
    for (const control of reportControls) {
        assert.ok(reportSection.includes(control), 'dashboard exposes ' + control);
    }
});

test('dashboard guests receive the download modals and public report shortcuts', () => {
    const modals = dashboard.slice(dashboard.indexOf('@section Modals'), dashboard.indexOf('@section Scripts'));
    assert.ok(!/@if\s*\(/.test(modals), 'download modals are rendered for guests');
    for (const name of ['Section', 'SkillInventory', 'OperatorNoSkill', 'Expiry', 'Disqualification', 'Obsoleted', 'Resign']) {
        const partial = 'Shared/_' + name + 'DownloadModal';
        assert.ok(modals.includes(partial), partial + ' is available to guests');
        assert.equal(modals.indexOf(partial), modals.lastIndexOf(partial), partial + ' is rendered once');
    }

    const shortcuts = dashboard.slice(
        dashboard.indexOf('<!-- RIGHT COLUMN: Quick Actions -->'),
        dashboard.indexOf('<!-- end db-right-col -->')
    );
    const cards = [...shortcuts.matchAll(/<(button|a)\b([^>]*)>([\s\S]*?)<\/\1>/g)];
    const expiry = cards.find(([, , , body]) => body.includes('>Skill Expiry Report<'));
    const reports = cards.find(([, , , body]) => body.includes('>Download Reports<'));
    assert.ok(expiry, 'the expiry report shortcut is available');
    assert.ok(reports, 'the download reports shortcut is available');
    assert.ok(expiry[2].includes('data-bs-toggle="@(Model.IsCurrentUserAdmin ? null : "modal")"'));
    assert.ok(expiry[2].includes('data-bs-target="@(Model.IsCurrentUserAdmin ? null : "#expiryModal")"'));
    assert.ok(reports[2].includes('/DownloadSection') && !reports[2].includes('/Login'));
});
