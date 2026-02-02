import { LogOut, RefreshCw, Users, Clock, CalendarCheck } from 'lucide-react';
import React from 'react';

const StatsCard = ({ title, value, icon: Icon, color }) => (
    <div className="bg-white p-6 rounded-xl shadow-sm border border-gray-100 flex items-center justify-between">
        <div>
            <p className="text-gray-500 text-sm font-medium">{title}</p>
            <p className="text-3xl font-bold mt-1 text-gray-800">{value}</p>
        </div>
        <div className={`p-4 rounded-full ${color}`}>
            <Icon size={24} className="text-white" />
        </div>
    </div>
);

export default StatsCard;
